# FastMove

High-performance Windows folder mover that outperforms XCOPY and ROBOCOPY.

FastMove uses kernel-level `CopyFileEx` P/Invoke with parallel I/O, unbuffered large-file transfers, and a dedicated USB/removable-drive pipeline to move directories as fast as the hardware allows.

## Features

- **Parallel small-file copies** via `CopyFileEx` with tuned thread count
- **Unbuffered I/O** (`COPY_FILE_NO_BUFFERING`) for large files (>100 MB) to bypass OS cache
- **USB-optimized pipeline** with double-buffered async reads, 1 MB buffers, `SequentialScan`, and destination pre-allocation
- **Instant same-volume moves** via metadata rename
- **Real-time progress** with transfer speed, ETA, and per-file tracking (Spectre.Console)
- **Instant cancellation** via Ctrl+C (kernel-level `pbCancel` flag)
- **Single-file release** — one 20 MB self-contained `.exe`, no runtime required

## Benchmarks

All benchmarks are enforced by the test suite — the build fails if FastMove is not faster.

| Scenario | FastMove vs | Result |
|---|---|---|
| 200 small files (64 KB) | `File.Copy` sequential | **Faster** |
| 200 small files (64 KB) | XCOPY | **Faster** |
| 200 small files (64 KB) | ROBOCOPY /MOVE | **Faster** |
| 50 MB single file | 4 KB stream copy | **Faster** |
| 50 MB single file | XCOPY | **Faster** |
| 50 MB single file | ROBOCOPY /MOVE | **Faster** |
| Mixed workload (85 files) | `File.Copy` sequential | **Faster** |
| Mixed workload (85 files) | XCOPY | **Faster** |
| Mixed workload (85 files) | ROBOCOPY /MOVE | **Faster** |
| Same-volume rename | Copy + delete | **>10x faster** |

Run benchmarks yourself:

```
dotnet test FastMove.Tests --filter "Category=Benchmark"
```

## Usage

```
fastmove <source> <destination>
```

**Examples:**

```bash
# Move a folder to another drive
fastmove D:\Projects\old-data E:\Archive\old-data

# Move within the same drive (instant rename)
fastmove C:\Users\me\Downloads\dataset C:\Data\dataset
```

**Cancel:** Press `Ctrl+C` at any time. The source directory is preserved on cancellation.

## Build

Requires [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
# Debug build
dotnet build FastMove

# Optimized release (R2R, trimmed, single-file)
dotnet publish FastMove -c Release -o ./publish

# Run tests
dotnet test FastMove.Tests
```

The release build includes ReadyToRun pre-compilation, partial trimming, TieredPGO, and speed-optimized codegen.

## License

MIT
