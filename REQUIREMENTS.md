# FastMove — Functional Requirements

This document captures the complete functional requirements of the FastMove project as of the current implementation. Its purpose is to give a future Claude session immediate, detailed understanding of what the project does, how it behaves, and how it is structured — without needing to re-read every source file.

---

## 1. What FastMove Is

FastMove is a high-performance Windows command-line tool that moves or copies a source directory tree to a destination. It outperforms XCOPY, ROBOCOPY, and naive `File.Copy` approaches through a combination of:

- Dual-drive strategy selection — considers both source and destination drives to choose optimal parallelism, copier, and I/O mode for each combination
- Win32 `CopyFileEx` P/Invoke with per-chunk progress callbacks and instant kernel-level cancellation
- Unbuffered I/O (`COPY_FILE_NO_BUFFERING`) for large files (≥100 MB) on local-to-local transfers (disabled when either drive is USB)
- Parallel small-file copying with `Parallel.ForEachAsync`, thread count clamped to `[2, ProcessorCount, 16]` for local drives or 3 when either drive is USB
- A dedicated USB/removable-drive pipeline using 1 MB double-buffered async reads, `FileOptions.SequentialScan`, and destination pre-allocation via `RandomAccess.SetLength`
- Instant same-volume moves via `Directory.Move` (metadata rename — no data copied)
- Concurrent scanning and moving: directory enumeration completes synchronously (fast), then file enumeration streams entries into a `Channel<FileEntry>` while the mover starts consuming immediately

The project targets .NET 8, runs on Windows x64, and is published as a single-file self-contained executable (~20 MB).

---

## 2. Project Structure

```
FastMove/           — the CLI executable project
FastMove.Tests/     — xUnit test project
```

**Source files:**

| File | Responsibility |
|------|---------------|
| `Program.cs` | Entry point; configures Spectre.Console.Cli `CommandApp<MoveCommand>`, sets app name `fastmove` and version `1.0.0`. Includes global exception handler (`AppDomain.UnhandledException`, `TaskScheduler.UnobservedTaskException`, top-level try/catch) that writes to stderr. Enables `PropagateExceptions()` on `CommandApp`. |
| `MoveCommand.cs` | `AsyncCommand<MoveSettings>` — orchestrates the full move pipeline |
| `MoveSettings.cs` | Spectre.Console.Cli `CommandSettings` — declares CLI arguments and options, converts to `MoveOptions` |
| `MoveOptions.cs` | Plain data record — options passed to `FileMover` and `FileScanner` |
| `FileScanner.cs` | Synchronous `Scan()` and streaming `ScanStreaming()` — enumerate source tree, apply attribute filtering |
| `StreamingScan.cs` | Context object for concurrent scan+move; holds `ChannelReader<FileEntry>` and accumulated stats |
| `FileMover.cs` | `MoveCrossVolume()` (batch) and `MoveStreaming()` (streaming) — copies files, deletes source |
| `UsbFileCopier.cs` | Double-buffered async file copier used for USB/removable sources |
| `NativeMethods.cs` | P/Invoke bindings for `CopyFileEx`, `CopyProgressRoutine`, and related flags/enums |
| `DriveDetection.cs` | `IsRemovableDrive(path)` — checks `DriveInfo.DriveType == Removable` first, then falls back to PowerShell subprocess querying `Get-Partition` + `Get-PhysicalDisk` for `BusType == 7` (USB) to detect USB HDDs/SSDs that report as `Fixed`. `IsUsbHdd(path)` — returns true when BusType is USB AND MediaType is HDD (3) or Unspecified (0). Shared `GetPhysicalDiskInfo()` helper queries both BusType and MediaType via `-EncodedCommand` (Base64 UTF-16LE) and parses JSON output, mapping string enum names to numeric values. Uses PowerShell subprocess instead of `System.Management` because the managed WMI library is incompatible with IL trimming (delegate COM stubs get stripped). |
| `ProgressTracker.cs` | Thread-safe, lock-free progress state using `Interlocked` — tracks discovered totals and copied progress |
| `ProgressDisplay.cs` | Spectre.Console progress rendering, ~20 Hz polling, streaming and batch overloads. Includes custom `LabeledElapsedColumn` (blue, "Elapsed") and `LabeledRemainingColumn` (yellow, "ETA") that replace the built-in time columns. Descriptions padded to fixed 48-char width to prevent column dancing. |
| `CompletionReport.cs` | Post-move summary — prints to console, saves to file, exposes `GenerateText()` for tests |

---

## 3. CLI Interface

### Usage

```
fastmove [options] <SOURCE> <DESTINATION>
```

Both `<SOURCE>` and `<DESTINATION>` are required positional arguments representing directory paths. `SOURCE` must exist or the command fails with a validation error. `DESTINATION` does not need to exist — it is created.

### Options

| Short | Long | Type | Default | Description |
|-------|------|------|---------|-------------|
| `-s` | `--skip <ATTRIBUTES>` | `string[]?` | none | Skip files/directories matching any of the specified `FileAttributes` enum names. Accepts repeatable flags (`--skip Hidden --skip System`) or comma-separated values (`--skip Hidden,System`). Parsed case-insensitively and bitwise-OR'd. |
| | `--ignore-inaccessible` / `--no-ignore-inaccessible` | `bool?` | `true` | When true, silently skips files/directories that throw access-denied errors during enumeration (delegates to `EnumerationOptions.IgnoreInaccessible`). `--no-ignore-inaccessible` surfaces these as errors. |
| `-t` | `--terminate-on-error` | `bool` | `false` | Stop immediately on first copy failure instead of continuing and recording the failure. |
| `-p` | `--preserve-source` | `bool` | `false` | Keep source directory after copying (copy mode). |
| `-o` | `--overwrite` | `bool` | `false` | Overwrite existing files at destination. When false, existing destination files are silently skipped and recorded. |
| `-r` | `--report <PATH>` | `string?` | none | Save completion report to the specified file path. |
| `-h` | `--help` | — | — | Show auto-generated help (Spectre.Console.Cli). |
| `-v` | `--version` | — | — | Show version (`1.0.0`). |

### `MoveOptions` — the internal representation

`MoveSettings.ToMoveOptions()` converts CLI settings to the internal `MoveOptions` record:

```csharp
internal sealed class MoveOptions {
    public FileAttributes AttributesToSkip { get; init; }   // default: FileAttributes.None
    public bool IgnoreInaccessible { get; init; } = true;
    public bool TerminateOnError { get; init; }
    public bool PreserveSource { get; init; }
    public bool Overwrite { get; init; }
    public static MoveOptions Default { get; } = new();
}
```

---

## 4. Move Pipeline — Full Execution Flow

### 4.1 Same-Volume Instant Rename

**Condition:** source and destination are on the same drive root AND `--preserve-source` is NOT set AND destination does NOT already exist.

**Behavior:** Calls `Directory.Move(source, destination)` — a metadata-only rename at the filesystem level. No data is copied. Completes in ~2 ms regardless of directory size. Reports "Move completed instantly!" with elapsed time in milliseconds.

**Fall-through:** If destination already exists on the same volume, the rename path is skipped and the cross-volume merge path is used instead.

### 4.2 Cross-Volume (or Merge) — Streaming Concurrent Scan+Move

This is the main path for all cases not handled by instant rename.

**Phase 0 — USB detection and strategy display:**
- `MoveCommand` calls `DriveDetection.IsRemovableDrive()` on both source and destination, displaying "(USB/removable)" tags or "No USB/removable drives detected".
- After scan setup, displays the selected strategy using `eitherHdd` / `eitherUsb` logic (e.g., "USB HDD pipeline", "USB pipeline", "Cross-volume parallel copy").

**Phase 1 — Synchronous directory enumeration (fast):**
- `FileScanner.ScanStreaming()` synchronously enumerates all subdirectories using `EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = options.IgnoreInaccessible, AttributesToSkip = FileAttributes.None }`.
- Directories whose `FileAttributes` match `options.AttributesToSkip` are skipped (not added to the list).
- Directories are created at the destination as they are discovered, guaranteeing parent dirs exist before child files arrive at the mover.
- `DriveDetection.IsRemovableDrive()` and `DriveDetection.IsUsbHdd()` are called on **both** source and destination drives.
- The `StreamingScan` object captures `IsSourceUsb`, `IsSourceUsbHdd`, `IsDestUsb`, and `IsDestUsbHdd` flags.

**Phase 2 — Background file enumeration (concurrent with moving):**
- A `BoundedChannel<FileEntry>(capacity: 256, SingleWriter: true, SingleReader: false, FullMode: Wait)` is created.
- `Task.Run` starts a background scanner that:
  - Enumerates files with the same `EnumerationOptions` (no `AttributesToSkip` — filtered manually for skip-reason tracking).
  - For each file, calls `GetSkipReason()` — if the file's attributes match `options.AttributesToSkip`, records it on `StreamingScan` (path + reason string) and skips.
  - Otherwise: calls `tracker.AddTotalBytes(size)` and `tracker.IncrementTotalFiles()` **before** writing to the channel (invariant: tracker totals always ≥ bytes that could be copied).
  - Writes `FileEntry(relativePath, size)` to the channel via `await channel.Writer.WriteAsync(entry, ct)`.
  - On completion: calls `channel.Writer.Complete()` (or `TryComplete(ex)` on exception).
- The `StreamingScan.Completion` task represents this background work.

**Moving — concurrent with Phase 2:**
- `FileMover.MoveStreaming()` starts immediately, consuming from the channel while scanning proceeds.
- Creates the full directory tree at destination first (from already-complete `scan.Directories` list).
- Creates `scan.DestinationRoot` itself first, then each relative subdirectory.
- Then consumes files from `scan.Files.ReadAllAsync(ct)`.

---

## 5. Copy Strategies

Strategy selection considers **both** source and destination drives, choosing the approach that is fastest for the specific combination. The bottleneck drive (typically USB) dictates parallelism and large-file handling.

### 5.1 Drive Classifications

| Classification | Detection |
|---|---|
| **Local** | Not USB (`DriveType.Fixed` with non-USB BusType, or network) |
| **USB Flash/SSD** | `IsRemovableDrive=true` AND `IsUsbHdd=false` |
| **USB HDD** | `IsRemovableDrive=true` AND `IsUsbHdd=true` (BusType=USB AND MediaType=HDD or Unspecified) |

### 5.2 Strategy Matrix (Source × Destination)

| Source | Destination | Parallelism | Large Files | Copier | Unbuffered |
|---|---|---|---|---|---|
| Local | Local | CPU-clamp(2–16) | Sequential | CopyFileEx | Yes (large) |
| Local | USB Flash/SSD | 3 | Parallel (3-way) | CopyFileEx | No |
| Local | USB HDD | 3 | Sequential | CopyFileEx | No |
| USB Flash/SSD | Local | 3 | Parallel (3-way) | UsbFileCopier | N/A |
| USB Flash/SSD | USB Flash/SSD | 3 | Parallel (3-way) | UsbFileCopier | N/A |
| USB Flash/SSD | USB HDD | 3 | Sequential | UsbFileCopier | N/A |
| USB HDD | Local | 3 | Sequential | UsbFileCopier | N/A |
| USB HDD | USB Flash/SSD | 3 | Sequential | UsbFileCopier | N/A |
| USB HDD | USB HDD | 3 | Sequential | UsbFileCopier | N/A |

### 5.3 Decision Rules

1. **Parallelism**: If either drive is USB → 3. Otherwise → `Math.Clamp(ProcessorCount, 2, 16)`. USB bus serialization makes high parallelism counterproductive — concurrent transfers contend for shared bandwidth.
2. **Serial large files**: If either drive is a USB HDD → large files (≥100 MB) copied sequentially to avoid head thrashing. If both drives are local → sequential for unbuffered I/O. If USB Flash/SSD (no HDD) → parallel at same parallelism as small files.
3. **Copier**: If source is USB → `UsbFileCopier` (SequentialScan, double-buffered, async). Otherwise → `CopyFileEx` (kernel copy, P/Invoke progress callback).
4. **Unbuffered I/O**: Only on the CopyFileEx path (non-USB source), and only when **neither** drive is USB. `COPY_FILE_NO_BUFFERING` bypasses the OS page cache, which hurts USB throughput (USB drives rely on OS write-back coalescing since most use "Quick Removal" policy with no device-level write caching).

### 5.4 `UsbFileCopier` — Double-Buffered Async Copier

**Used when:** source is USB (any USB type). Copier choice is based on source only.

**`UsbFileCopier.CopyFileAsync()`:**
- Opens source with `FileOptions.SequentialScan | FileOptions.Asynchronous` (maximizes OS read-ahead prefetching on the USB bus).
- Opens destination with `FileOptions.Asynchronous`, mode `CreateNew`.
- Pre-allocates destination via `RandomAccess.SetLength(destHandle, fileSize)` to reduce NTFS fragmentation.
- Double-buffered pipeline with 1 MB buffers (`bufferA` / `bufferB`):
  - Reads first chunk into `bufferA`.
  - Loop: concurrently `WriteAsync(bufferA)` to destination while `ReadAsync` fills `bufferB`; swaps buffers each iteration.
- Updates `tracker.AddBytes(writtenBytes)` and `tracker.SetCurrentFileProgress(destOffset)` each iteration.
- Handles zero-length files by creating an empty file.

### 5.5 `CopyFileEx` P/Invoke — Kernel-Level Copier

**Used when:** source is local/network (non-USB). Parallelism and unbuffered I/O depend on whether the destination is USB.

**`CopySingleFile()` — the core copy operation:**
- Calls Win32 `CopyFileEx` via P/Invoke.
- Flags:
  - `COPY_FILE_FAIL_IF_EXISTS` when `overwrite = false`.
  - `COPY_FILE_NO_BUFFERING` when `useUnbuffered = true` (large files, only when neither drive is USB).
- `CopyProgressRoutine` callback:
  - Called per chunk with `totalBytesTransferred`.
  - Computes `delta = totalBytesTransferred - previousBytes` and calls `tracker.AddBytes(delta)`.
  - Calls `tracker.SetCurrentFileProgress(totalBytesTransferred)`.
  - Checks `_cancelFlag` — returns `PROGRESS_CANCEL` if set, causing `CopyFileEx` to abort.
- Win32 error 1235 (`ERROR_REQUEST_ABORTED`) or `IsCancelled` → throws `OperationCanceledException`.
- Other failure → throws `IOException` with Win32 error code.
- On success: calls `tracker.ReportFileComplete()`.

### 5.6 Existing-File Handling (both strategies)

Before copying, if `!options.Overwrite && File.Exists(dst)`:
- Records the relative path in `_skippedExisting` (thread-safe `lock`).
- Calls `tracker.AddBytes(file.Size)` and `tracker.ReportFileComplete()` to keep progress accurate.
- Does NOT count as a failure. The operation continues.

### 5.7 Error Handling During Copy

**Default behavior (`TerminateOnError = false`):**
- Catches all exceptions except `OperationCanceledException`.
- Records in `_failedFiles` list (relative path + exception message).
- Increments `_failedCount` atomically.
- Calls `tracker.ReportFileComplete()` to keep progress moving.
- Continues processing remaining files.

**`TerminateOnError = true`:**
- Exceptions propagate directly, aborting `Parallel.ForEachAsync` or the sequential loop.
- The `OperationCanceledException` catch is always re-thrown regardless of `TerminateOnError`.

### 5.8 Source Deletion

After all files are processed:
- Source is deleted with `Directory.Delete(scan.SourceRoot, recursive: true)` **only if** `!options.PreserveSource && FailedCount == 0`.
- If any files failed, source is preserved.
- If cancelled, the catch block returns without deleting source.
- Skipped-existing files do NOT count as failures — source is still deleted if that's the only "non-success" outcome.

---

## 6. File Filtering

### Attribute-Based Filtering (`--skip`)

`GetSkipReason(FileAttributes attrs, MoveOptions options)`:
- Computes `matched = attrs & options.AttributesToSkip`.
- If `matched == 0`, returns null (file is not skipped).
- Otherwise iterates `Enum.GetValues<FileAttributes>()` to find the first matching bit and returns its name (e.g. `"Hidden"`, `"System"`, `"ReadOnly"`).
- Returns `matched.ToString()` as fallback for combined/unnamed attribute flags.

`ShouldSkip(FileAttributes attrs, MoveOptions options)`:
- Returns `(attrs & options.AttributesToSkip) != 0`.
- Used for directory filtering (directories don't get added to `SkippedFiles` — they're just omitted from the `Directories` list).

Files with a non-null skip reason are recorded in `StreamingScan._skippedFiles` as `(relativePath, reason)` and counted in `_skippedCount`. They do not enter the copy channel.

**Important:** `EnumerationOptions.AttributesToSkip` is always set to `FileAttributes.None` — filtering is done manually so that skip reasons can be recorded for the completion report.

### Inaccessible Files/Directories

`EnumerationOptions.IgnoreInaccessible` is set from `options.IgnoreInaccessible` (default `true`). When true, the .NET runtime silently skips entries that would throw access-denied errors during enumeration. When false (`--no-ignore-inaccessible`), such errors propagate as exceptions.

---

## 7. Progress Tracking

`ProgressTracker` is thread-safe using `Interlocked` operations exclusively (no locks). It tracks:

| Property | Mutated by | Read by |
|----------|-----------|---------|
| `TotalBytes` | `AddTotalBytes(delta)` — scanner, grows during scan | Progress display (MaxValue) |
| `TotalFiles` | `IncrementTotalFiles()` — scanner | Progress display (description) |
| `BytesCopied` | `AddBytes(delta)` — copy callbacks | Progress display (Value) |
| `FilesCopied` | `ReportFileComplete()` — after each file | Progress display (description) |
| `CurrentFileName` | `SetCurrentFile(name, size)` — receives relative path from source root, not just filename | Per-file progress bar |
| `CurrentFileSize` | `SetCurrentFile(name, size)` | Per-file progress bar (MaxValue) |
| `CurrentFileBytes` | `SetCurrentFileProgress(bytes)` | Per-file progress bar (Value) |

Two constructors:
- `ProgressTracker(long totalBytes, int totalFiles)` — used by batch path (tests, legacy).
- `ProgressTracker()` — used by streaming path; starts at 0/0, grows atomically.

**Key invariant:** `tracker.AddTotalBytes(size)` and `tracker.IncrementTotalFiles()` are called **before** writing to the channel, so `TotalBytes >= BytesCopied` always holds.

---

## 8. Progress Display

`ProgressDisplay.RunWithProgress()` has two overloads:

**Batch (legacy, used by tests indirectly):** Takes `ScanResult scan, ProgressTracker tracker, Func<...> copyAction, CancellationToken ct`. Sets `overallTask.MaxValue = scan.TotalBytes` once at start. Description uses `scan.FileCount`.

**Streaming (used by `MoveCommand`):** Takes `ProgressTracker tracker, Func<...> copyAction, CancellationToken ct`. In 20 Hz poll loop:
- `overallTask.MaxValue = Math.Max(tracker.TotalBytes, 1)` — grows as scanner discovers files.
- `overallTask.Value = tracker.BytesCopied`.
- Description: `$"Moving {tracker.FilesCopied}/{tracker.TotalFiles} files"`.
- Per-file bar: `fileTask.MaxValue = currentFileSize`, `fileTask.Value = currentFileBytes`, description = truncated filename (≤45 chars, `...` prefix if truncated).
- Initial per-file description: `"Scanning..."` before any file starts.

**Spectre.Console columns:** `TaskDescriptionColumn`, `ProgressBarColumn`, `PercentageColumn`, `DownloadedColumn`, `TransferSpeedColumn`, `LabeledElapsedColumn` (custom, blue, "Elapsed hh:mm:ss", width 16), `LabeledRemainingColumn` (custom, yellow, "ETA hh:mm:ss", width 12). AutoClear: false. HideCompleted: false. Both custom columns extend `ProgressColumn` with `NoWrap = true` and fixed `GetColumnWidth()`.

**Fixed-width descriptions:** All per-file descriptions are padded/truncated to exactly 48 characters to prevent column dancing from variable-length filenames. Uses `FixedWidthName()` helper that handles Spectre markup escaping.

**Note on percentage during streaming:** Because `TotalBytes` grows as scanning proceeds, the percentage may decrease early in the operation (e.g., 50% drops to 5% as more files are discovered). This is expected and correct — the user sees work happening immediately.

---

## 9. Cancellation

Two-layer cancellation:

1. **`CancellationToken` / `CancellationTokenSource`:** Threads through all async operations. Checked every 5000 files in the file enumeration loop. Checked before each directory creation. `Parallel.ForEachAsync` receives it in `ParallelOptions`. Causes `OperationCanceledException` which propagates to `MoveCommand`, which prints a cancellation message and returns exit code 1.

2. **`_cancelFlag` (int) / `FileMover.RequestCancel()`:** Checked inside the `CopyProgressRoutine` callback for each copied chunk. Returns `PROGRESS_CANCEL` to abort `CopyFileEx` mid-transfer. This provides kernel-level instant cancellation without waiting for a full buffer to flush. Both mechanisms are triggered simultaneously on `Ctrl+C`.

**Source preservation on cancellation:** The `OperationCanceledException` catch in `MoveCommand` returns without deleting the source directory.

---

## 10. Completion Report

`CompletionReport` is constructed after the move completes with `ScanResult scan, FileMover mover, MoveOptions options, TimeSpan elapsed`.

**Fields displayed:**
- `Files:` — `scan.FileCount` (number of files that were moved/copied)
- `Size:` — `scan.TotalBytes` formatted as B/KB/MB/GB/TB
- `Time:` — elapsed seconds (1 decimal place)
- `Action:` — one of `"moved"`, `"copied"` (if `PreserveSource`), `"moved with errors"` (if `FailedCount > 0`)

**Skipped files section** (shown if any skipped):
- Combines `scan.SkippedFiles` (attribute-filtered by scanner) with `mover.SkippedExisting` (already-exists-at-destination).
- Format: `  <relativePath> — <reason>` (e.g. `  folder/file.txt — Hidden` or `  file.bin — already exists at destination`)

**Failed files section** (shown if any failed):
- From `mover.FailedFiles`: `  <relativePath> — <errorMessage>`

Three output methods:
- `Print()` — writes to `AnsiConsole` with color markup.
- `SaveToFile(path)` — writes plain text to a file.
- `GenerateText()` — returns plain text (used by tests).

**Optional file report:** If `--report <PATH>` was specified, `SaveToFile` is called after `Print`.

---

## 11. Exit Codes

| Code | Meaning |
|------|---------|
| `0` | All files moved/copied successfully (skipped-existing is not an error) |
| `1` | One or more files failed to copy |
| `1` | Operation was cancelled |
| `1` | Unhandled exception (shown via `ShowError`) |
| Error (validation) | Source directory does not exist |

---

## 12. Console Output Sequence (Cross-Volume/Merge)

```
FastMove
  From: <source> (USB/removable)          ← if USB source detected
  To:   <destination> (USB/removable)     ← if USB destination detected
  No USB/removable drives detected        ← if neither is USB
  [dim]Skipping files with attributes: Hidden, System[/dim]   (if --skip used)
  [dim]Terminating on first error[/dim]                        (if --terminate-on-error)
  [dim]Preserving source (copy mode)[/dim]                     (if --preserve-source)
  [dim]Overwriting existing files[/dim]                        (if --overwrite)

Strategy: <strategy name and rationale>
  Examples:
    "Same-volume metadata rename (destination doesn't exist, no data copy needed)"
    "Cross-volume merge (same volume but destination already exists)"
    "USB HDD pipeline (serial large files, 3-way small files)"
    "USB pipeline (3-way parallelism, double-buffered I/O)"
    "Cross-volume parallel copy (N-way parallelism, unbuffered I/O for large files)"
Moving files...

[Spectre.Console progress bars — two rows: overall + current file]
  Columns: description (48 chars fixed) | bar | % | size | speed | Elapsed hh:mm:ss | ETA hh:mm:ss

  [dim]Skipped N file(s) due to attributes[/dim]   (if any skipped)

[Completion Report printed by CompletionReport.Print()]
```

For same-volume instant move:
```
FastMove
  From: ...
  To:   ...

Same volume detected - performing instant metadata rename...
Move completed instantly! (N ms)
```

---

## 13. Type Relationships and Data Flow

```
MoveCommand
  ├─ DriveDetection.IsRemovableDrive(source/dest) → USB tags in header
  └─ FileScanner.ScanStreaming(source, dest, options, tracker, ct)
       Phase 0 (sync): DriveDetection on both source + dest → set IsSource/IsDestUsb/UsbHdd
       Phase 1 (sync): populate StreamingScan.Directories, create dest dirs
       Phase 2 (background Task): enumerate files → Channel<FileEntry>
             ├─ RecordSkipped() → StreamingScan._skippedFiles
             └─ tracker.AddTotalBytes / IncrementTotalFiles + channel.Writer.WriteAsync
       returns: StreamingScan { ..., IsSourceUsb, IsSourceUsbHdd, IsDestUsb, IsDestUsbHdd }
  └─ Strategy display (based on eitherHdd, eitherUsb, IsSameVolume)
  └─ ProgressDisplay.RunWithProgress(tracker, copyAction, ct)     [streaming overload]
       └─ FileMover.MoveStreaming(streamingScan, tracker, options, ct)
             Computes: eitherUsb, eitherHdd, useUsbCopier, serialLarge, parallelism, unbuffered
             ├─ CreateDirectory for each dir in streamingScan.Directories
             ├─ USB source: UsbFileCopier (serial large if eitherHdd, else all parallel)
             └─ Local source: CopyFileEx (serial large if eitherHdd or both local, else all parallel)
                   Unbuffered I/O only when neither drive is USB
                   └─ CopyProgressRoutine → tracker.AddBytes / SetCurrentFileProgress
  └─ await streamingScan.Completion   (ensure scanner finished)
  └─ streamingScan.ToScanResult(tracker)
  └─ CompletionReport(scanResult, mover, options, elapsed).Print()
```

---

## 14. `StreamingScan` — Post-Move `ScanResult`

`StreamingScan.ToScanResult(tracker)` builds a `ScanResult` for `CompletionReport`:
- `TotalBytes = tracker.TotalBytes` (final accumulated total)
- `FileCount = tracker.TotalFiles` (final count)
- `LargeFileCount` — tracked via `RecordLargeFile()` calls during scan
- `IsSourceUsb`, `IsSourceUsbHdd`, `IsDestUsb`, `IsDestUsbHdd` — propagated from `StreamingScan`
- `SkippedFiles` — list of `(path, reason)` tuples populated during scan
- `Files = []` (empty — files were streamed, not collected; `CompletionReport` does not read this field)
- `Directories` — the fully-enumerated list from Phase 1

---

## 15. Performance Requirements (Enforced by Tests)

The following benchmarks are in `BenchmarkTests` (`[Trait("Category", "Benchmark")]`). They **fail if FastMove is not faster** (median of 3 runs after 1 warmup run):

| Scenario | Baseline | Requirement |
|----------|---------|-------------|
| 200 × 64 KB files | `File.Copy` sequential | FastMove must be faster |
| 200 × 64 KB files | Windows XCOPY | FastMove must be faster |
| 200 × 64 KB files | Windows ROBOCOPY /MOVE | FastMove must be faster |
| 1 × 50 MB file | Manual 4 KB stream copy | FastMove must be faster |
| 1 × 50 MB file | Windows XCOPY | FastMove must be faster |
| 1 × 50 MB file | Windows ROBOCOPY /MOVE | FastMove must be faster |
| Mixed workload (85 files) | `File.Copy` sequential | FastMove must be faster |
| Mixed workload (85 files) | Windows XCOPY | FastMove must be faster |
| Mixed workload (85 files) | Windows ROBOCOPY /MOVE | FastMove must be faster |
| Same-volume rename (100 × 128 KB files) | Copy+delete | FastMove must be faster AND at least 10× faster |
| 300 × 32 KB files | Sequential `File.Copy` | FastMove parallel must be faster |
| USB pipeline on local disk | CopyFileEx | USB pipeline must be within 5× of CopyFileEx |

USB pipeline benchmark against naive sequential is **skipped** (requires actual USB hardware).

---

## 16. Test Coverage Summary

All tests are in `FastMove.Tests` and use xUnit. Test helper pattern: `IDisposable` with temp directory cleanup.

| Test Class | What It Covers |
|------------|---------------|
| `MoveOptionsTests` | `MoveOptions.Default` has `AttributesToSkip == 0`, `IgnoreInaccessible == true`, all bools false. Properties can be set. |
| `FileScannerTests` | `Scan()` empty dir, files with counts/bytes, subdirectories, relative paths, cancellation, large file count. |
| `FileFilteringTests` | `AttributesToSkip = Hidden` excludes hidden files (reason = `"Hidden"`), `System` (reason = `"System"`), combined, no-skip includes all, hidden directories excluded from `Directories` list. |
| `CrossVolumeMoveTests` | `MoveCrossVolume`: copies all files, deletes source, preserves directory structure, cancellation leaves source intact, empty subdirectories created at destination. |
| `OverwriteTests` | Default skips existing destination files, `Overwrite = true` overwrites, merge into existing destination works. |
| `PreserveSourceTests` | `PreserveSource = true` keeps source and copies to destination (both sync and cross-volume paths). |
| `ErrorHandlingTests` | Default skips existing and continues (skips ≠ failures), `TerminateOnError` throws on real failure, all-success deletes source, failure preserves source. |
| `CompletionReportTests` | Report includes failed files with reasons, skipped files with reasons, correct action string (`moved`/`copied`/`moved with errors`). |
| `ProgressTrackerTests` | Initial state, `AddBytes`, `ReportFileComplete`, `SetCurrentFile`, thread-safety of `AddBytes` and `ReportFileComplete`. New: `ParameterlessConstructor_StartsAtZero`, `AddTotalBytes`, `IncrementTotalFiles`, `ConcurrentAddTotalBytes_IsThreadSafe`. |
| `StreamingScanTests` | `ScanStreaming` empty dir, files stream, directories populated after completion, `ToScanResult` matches sync scan, skipped files recorded, tracker totals grow during enumeration, `IsSourceUsbHdd` and `IsDestUsb`/`IsDestUsbHdd` propagated through `ToScanResult`. |
| `StreamingMoveTests` | `MoveStreaming` copies all files + deletes source, preserves directory structure, empty subdirectories created, cancellation leaves source intact, `PreserveSource` keeps source. |
| `UsbFileCopierTests` | USB copier copies files correctly, handles large files, handles empty files, updates tracker. |
| `UsbCrossVolumeMoveTests` | USB path through `MoveCrossVolume` end-to-end. |
| `DriveDetectionTests` | `IsRemovableDrive` returns false for local paths, handles invalid paths. `IsUsbHdd` returns false for local paths, handles invalid/empty paths. WMI BusType fallback detects USB HDDs/SSDs that report as `Fixed`. |
| `TruncateNameTests` | `TruncateName` truncates long names with `...` prefix. |
| `FormatBytesTests` | `FormatBytes` formats B/KB/MB/GB/TB correctly. |
| `BenchmarkTests` | Performance benchmarks (see §15). USB benchmark skipped. |

---

## 17. Developer Rules

These rules are enforced via `CLAUDE.md` and must be followed by any future session:

1. **TDD:** Write failing tests first, then implement the minimal code to make them pass. Every new feature or behavior change must have corresponding test coverage.

2. **Atomic commits:** Each commit represents a single logical change. Break up work into multiple commits if necessary. Commit upon completion of every task.

3. **Markdown:** Use GitHub Flavored Markdown (GFM) for all `.md` files.

4. **MCP tools over bash:** Prefer MCP filesystem tools over shell commands like `cat`, `ls`, `find`.

---

## 18. Build System

- Target framework: `net8.0`
- Runtime: `win-x64`
- Dependencies: `Spectre.Console`, `Spectre.Console.Cli`
- Release publish: `dotnet publish FastMove -c Release -o ./publish` produces a single-file self-contained executable with ReadyToRun, partial trimming, TieredPGO, and speed-optimized codegen.
- `System.Threading.Channels` is used for the streaming pipeline; it is included in the .NET 8 runtime — no additional package reference needed.
