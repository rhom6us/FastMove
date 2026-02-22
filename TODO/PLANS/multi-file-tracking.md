# Plan: Multi-File Progress Tracking

## Context

FastMove copies files in parallel (up to 16 threads for local, 3 for USB), but the progress display only shows 2 rows: one overall bar and one per-file bar showing whichever file last called `tracker.SetCurrentFile()`. The user wants to see all concurrent files as individual progress bars. This requires changes to three layers: the tracker (thread-safe state), the display (Spectre.Console tasks), and the copy callers (FileMover + UsbFileCopier).

## Design

### Core Approach

Replace the single-file tracking in `ProgressTracker` with a **slot-based** `ConcurrentDictionary<int, FileSlot>`. Each parallel copy thread calls `BeginFile()` to get a slot ID, updates progress via the slot, and calls `EndFile()` when done. The display polling loop reads the active slots and manages Spectre.Console `ProgressTask` objects dynamically — adding new ones when files start, marking them complete when files finish. `HideCompleted(true)` auto-hides finished file rows so only active files are visible at any time.

### Overall task visibility

To prevent the overall bar from auto-hiding during the operation (since `HideCompleted(true)` hides any task where `Value >= MaxValue`), the polling loop keeps `MaxValue = Math.Max(totalBytes, bytesCopied + 1)`. The final update after `copyWork` completes sets the true values.

## Step 1: Add `FileSlot` class and slot API to `ProgressTracker.cs`

**Add** `FileSlot` class (nested or sibling):
```csharp
internal sealed class FileSlot {
    public readonly string Name;
    public readonly long Size;
    private long _bytes;
    public FileSlot(string name, long size) { Name = name; Size = size; }
    public long Bytes => Interlocked.Read(ref _bytes);
    public void SetProgress(long bytes) => Interlocked.Exchange(ref _bytes, bytes);
}
```

**Add** to `ProgressTracker`:
```csharp
private readonly ConcurrentDictionary<int, FileSlot> _activeFiles = new();
private int _nextSlotId;

public int BeginFile(string name, long size) {
    var id = Interlocked.Increment(ref _nextSlotId);
    _activeFiles[id] = new FileSlot(name, size);
    return id;
}

public void UpdateFileProgress(int slotId, long bytes) {
    if (_activeFiles.TryGetValue(slotId, out var slot))
        slot.SetProgress(bytes);
}

public long GetSlotProgress(int slotId) =>
    _activeFiles.TryGetValue(slotId, out var slot) ? slot.Bytes : 0;

public void EndFile(int slotId) {
    _activeFiles.TryRemove(slotId, out _);
    Interlocked.Increment(ref _filesCopied);
}

public List<KeyValuePair<int, FileSlot>> GetActiveFilesSnapshot() => _activeFiles.ToList();
```

**Remove**: `_currentFileName`, `_currentFileSize`, `_currentFileBytes`, `SetCurrentFile()`, `SetCurrentFileProgress()`, `CurrentFileName`, `CurrentFileSize`, `CurrentFileBytes` properties.

**Keep**: `ReportFileComplete()` — simplified to just `Interlocked.Increment(ref _filesCopied)` (used for skipped files that don't need a slot). Remove the `Interlocked.Exchange(ref _currentFileBytes, 0)` line from it.

## Step 2: Update `ProgressDisplay.cs` — dynamic multi-file tasks

**Both overloads** (`RunWithProgress` batch and streaming):

- Change `HideCompleted(false)` → `HideCompleted(true)`
- Remove the single `fileTask` variable
- Add `var fileTaskMap = new Dictionary<int, ProgressTask>();`
- Replace `UpdateTasks`/`UpdateStreamingTasks` with a new `UpdateMultiFileTasks` method

**New `UpdateMultiFileTasks` method:**
```csharp
private static void UpdateMultiFileTasks(
    ProgressTask overallTask, Dictionary<int, ProgressTask> fileTaskMap,
    ProgressContext ctx, ProgressTracker tracker,
    long totalBytes, bool isFinalUpdate) {

    var bytesCopied = tracker.BytesCopied;

    // Keep overall visible during operation; let it complete on final update
    overallTask.MaxValue = isFinalUpdate
        ? Math.Max(totalBytes, 1)
        : Math.Max(totalBytes, bytesCopied + 1);
    overallTask.Value = bytesCopied;
    overallTask.Description =
        PadMarkup($"Moving {tracker.FilesCopied}/{tracker.TotalFiles} files", bold: true);

    // Snapshot active files from tracker
    var activeFiles = tracker.GetActiveFilesSnapshot();
    var activeIds = new HashSet<int>(activeFiles.Count);

    foreach (var (slotId, slot) in activeFiles) {
        activeIds.Add(slotId);
        if (!fileTaskMap.TryGetValue(slotId, out var task)) {
            task = ctx.AddTask(FixedWidthName(slot.Name, DescWidth),
                maxValue: Math.Max(slot.Size, 1));
            fileTaskMap[slotId] = task;
        }
        task.Value = Math.Min(slot.Bytes, slot.Size);
    }

    // Mark completed file tasks as finished (HideCompleted auto-hides them)
    var toRemove = new List<int>();
    foreach (var (slotId, task) in fileTaskMap) {
        if (!activeIds.Contains(slotId)) {
            task.Value = task.MaxValue;
            toRemove.Add(slotId);
        }
    }
    foreach (var id in toRemove)
        fileTaskMap.Remove(id);
}
```

**Batch overload** polling loop change:
```csharp
var fileTaskMap = new Dictionary<int, ProgressTask>();
var copyWork = copyAction(tracker, ct);
while (!copyWork.IsCompleted) {
    UpdateMultiFileTasks(overallTask, fileTaskMap, ctx, tracker, scan.TotalBytes, false);
    await Task.Delay(50, CancellationToken.None);
}
UpdateMultiFileTasks(overallTask, fileTaskMap, ctx, tracker, scan.TotalBytes, true);
await copyWork;
```

**Streaming overload** — same pattern but reads `tracker.TotalBytes` dynamically:
```csharp
var fileTaskMap = new Dictionary<int, ProgressTask>();
var copyWork = copyAction(tracker, ct);
while (!copyWork.IsCompleted) {
    UpdateMultiFileTasks(overallTask, fileTaskMap, ctx, tracker, tracker.TotalBytes, false);
    await Task.Delay(50, CancellationToken.None);
}
UpdateMultiFileTasks(overallTask, fileTaskMap, ctx, tracker, tracker.TotalBytes, true);
await copyWork;
```

Remove `UpdateTasks` and `UpdateStreamingTasks` methods (replaced by `UpdateMultiFileTasks`).

## Step 3: Update `FileMover.cs` — slot-based lifecycle

### `CopySingleFileWithOptions` (line 104):
```csharp
// Skip path (no slot needed):
if (!options.Overwrite && File.Exists(dst)) {
    RecordSkippedExisting(file.RelativePath);
    tracker.AddBytes(file.Size);
    tracker.ReportFileComplete();
    return;
}

// Copy path:
int slotId = tracker.BeginFile(file.RelativePath, file.Size);
try {
    CopySingleFile(src, dst, slotId, file.Size, tracker, useUnbuffered, options.Overwrite);
    tracker.EndFile(slotId);
} catch (OperationCanceledException) {
    tracker.EndFile(slotId);
    throw;
} catch (Exception ex) when (!options.TerminateOnError) {
    RecordFailure(file.RelativePath, ex.Message);
    tracker.EndFile(slotId);
}
```

### `CopySingleFile` (line 285):
- Change parameter: `string relativePath` → `int slotId`
- Remove: `tracker.SetCurrentFile(relativePath, fileSize);`
- Change callback: `tracker.SetCurrentFileProgress(totalBytesTransferred)` → `tracker.UpdateFileProgress(slotId, totalBytesTransferred)`
- Remove: `tracker.ReportFileComplete();` at line 326 (caller handles via EndFile)

### `CopyUsbFile` (line 225):
```csharp
// Skip path (no slot needed):
if (!options.Overwrite && File.Exists(dst)) {
    RecordSkippedExisting(file.RelativePath);
    tracker.AddBytes(file.Size);
    tracker.ReportFileComplete();
    return;
}

// Copy path:
int slotId = tracker.BeginFile(file.RelativePath, file.Size);
try {
    await UsbFileCopier.CopyFileAsync(src, dst, slotId, file.Size, tracker, ct);
    tracker.EndFile(slotId);
} catch (OperationCanceledException) {
    tracker.EndFile(slotId);
    throw;
} catch (Exception ex) when (!options.TerminateOnError) {
    RecordFailure(file.RelativePath, ex.Message);
    long remaining = file.Size - tracker.GetSlotProgress(slotId);
    tracker.AddBytes(remaining);
    tracker.EndFile(slotId);
}
```

## Step 4: Update `UsbFileCopier.cs` — receive slotId

Change signature: `string relativePath` → `int slotId`
- Remove: `tracker.SetCurrentFile(relativePath, fileSize);`
- Change: `tracker.SetCurrentFileProgress(destOffset)` → `tracker.UpdateFileProgress(slotId, destOffset)`
- Remove: `tracker.ReportFileComplete();` (caller handles via EndFile)

## Step 5: Update tests

### `ProgressTrackerTests`
- Remove tests for `SetCurrentFile`, `CurrentFileName`, `CurrentFileSize`, `CurrentFileBytes`
- Add tests for:
  - `BeginFile` returns incrementing IDs
  - `UpdateFileProgress` updates slot bytes
  - `EndFile` removes slot and increments FilesCopied
  - `GetSlotProgress` returns correct bytes (or 0 for invalid ID)
  - `GetActiveFilesSnapshot` returns current active files
  - Concurrent `BeginFile`/`EndFile` is thread-safe

### `UsbFileCopierTests`
- Before `CopyFileAsync`: call `tracker.BeginFile(name, size)` to get slotId
- Pass `slotId` instead of `relativePath` to `CopyFileAsync`
- After `CopyFileAsync`: call `tracker.EndFile(slotId)`
- Update assertions (no more CurrentFileName etc.)

### Other test classes
- `CrossVolumeMoveTests`, `StreamingMoveTests`, `UsbCrossVolumeMoveTests`: use `MoveCrossVolume`/`MoveStreaming` which handle slots internally — should work as-is
- `StreamingScanTests`: no per-file tracking — unaffected

## Step 6: Update markdown (README.md, REQUIREMENTS.md)

- **README.md** Features: update "Real-time progress" bullet to mention multi-file tracking
- **REQUIREMENTS.md** §7: replace single-file tracking description with slot-based API
- **REQUIREMENTS.md** §8: update progress display to describe dynamic multi-file tasks with HideCompleted

## Files to modify

| File | Changes |
|------|---------|
| `FastMove/ProgressTracker.cs` | Add FileSlot class, slot API; remove single-file state |
| `FastMove/ProgressDisplay.cs` | HideCompleted(true), dynamic file tasks, UpdateMultiFileTasks |
| `FastMove/FileMover.cs` | BeginFile/EndFile lifecycle in wrappers; slotId in CopySingleFile |
| `FastMove/UsbFileCopier.cs` | slotId parameter; remove SetCurrentFile/ReportFileComplete |
| `FastMove.Tests/ProgressTrackerTests.cs` | Rewrite single-file tests as slot-based tests |
| `FastMove.Tests/UsbFileCopierTests.cs` | Use BeginFile/EndFile around CopyFileAsync |
| `README.md` | Update progress tracking description |
| `REQUIREMENTS.md` | Update §7 and §8 |

## Verification

1. `dotnet build --nologo -v q` — must succeed
2. `dotnet test FastMove.Tests --filter "FullyQualifiedName!~Benchmark"` — all tests pass
3. `dotnet publish FastMove -c Release --nologo` — publish succeeds
4. Run against a real directory to visually confirm multiple file rows appear/disappear
