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

All benchmarks are enforced by the test suite — the build fails if FastMove is not faster. Median of 3 runs after warmup, Windows 10 x64.

| Scenario | FastMove | Baseline | Speedup |
|---|---|---|---|
| 200 x 64 KB files vs `File.Copy` | 347 ms | 536 ms | **1.5x** |
| 200 x 64 KB files vs XCOPY | 278 ms | 953 ms | **3.4x** |
| 200 x 64 KB files vs ROBOCOPY | 236 ms | 381 ms | **1.6x** |
| 1 x 50 MB file vs 4 KB stream | 51 ms | 216 ms | **4.2x** |
| 1 x 50 MB file vs XCOPY | 27 ms | 172 ms | **6.4x** |
| 1 x 50 MB file vs ROBOCOPY | 28 ms | 114 ms | **4.1x** |
| Mixed (85 files) vs `File.Copy` | 159 ms | 188 ms | **1.2x** |
| Mixed (85 files) vs XCOPY | 1254 ms | 2566 ms | **2.0x** |
| Mixed (85 files) vs ROBOCOPY | 152 ms | 1784 ms | **11.7x** |
| Same-volume rename (100 files) | 2 ms | 916 ms | **378x** |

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
