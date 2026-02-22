using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace FastMove;

internal sealed class FileMover {
    private int _cancelFlag;
    private int _failedCount;
    private readonly List<(string Path, string Reason)> _failedFiles = new();
    private readonly List<string> _skippedExisting = new();

    public void RequestCancel() => Interlocked.Exchange(ref _cancelFlag, 1);

    public bool IsCancelled => Volatile.Read(ref _cancelFlag) != 0;

    public int FailedCount => Volatile.Read(ref _failedCount);

    public IReadOnlyList<(string Path, string Reason)> FailedFiles {
        get { lock (_failedFiles) return _failedFiles.ToList(); }
    }

    public IReadOnlyList<string> SkippedExisting {
        get { lock (_skippedExisting) return _skippedExisting.ToList(); }
    }

    public static bool IsSameVolume(string source, string destination) {
        var sourceRoot = Path.GetPathRoot(Path.GetFullPath(source));
        var destRoot = Path.GetPathRoot(Path.GetFullPath(destination));
        return string.Equals(sourceRoot, destRoot, StringComparison.OrdinalIgnoreCase);
    }

    public static void MoveSameVolume(string source, string destination) {
        var destParent = Path.GetDirectoryName(destination);
        if (destParent != null && !Directory.Exists(destParent))
            Directory.CreateDirectory(destParent);

        Directory.Move(source, destination);
    }

    public async Task MoveCrossVolume(ScanResult scan, ProgressTracker tracker, CancellationToken ct)
        => await MoveCrossVolume(scan, tracker, MoveOptions.Default, ct);

    public async Task MoveCrossVolume(ScanResult scan, ProgressTracker tracker, MoveOptions options, CancellationToken ct) {
        // Create directory structure at destination
        foreach (var relDir in scan.Directories) {
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.Combine(scan.DestinationRoot, relDir));
        }

        // Also create the root destination directory
        Directory.CreateDirectory(scan.DestinationRoot);

        // Strategy: consider both source and destination drive types
        bool eitherUsb = scan.IsSourceUsb || scan.IsDestUsb;
        bool eitherHdd = scan.IsSourceUsbHdd || scan.IsDestUsbHdd;
        bool useUsbCopier = scan.IsSourceUsb;
        bool serialLarge = eitherHdd || !eitherUsb;
        int parallelism = eitherUsb ? 3 : Math.Clamp(Environment.ProcessorCount, 2, 16);
        bool unbuffered = !eitherUsb;

        if (useUsbCopier) {
            await CopyUsbFiles(scan.Files, scan.SourceRoot, scan.DestinationRoot,
                serialLarge, parallelism, tracker, options, ct);
        } else if (serialLarge) {
            // Local/network source with serial large files (both local, or dest is USB HDD)
            const long largeThreshold = 100L * 1024 * 1024;
            var largeFiles = new List<FileEntry>();
            var smallFiles = new List<FileEntry>();

            foreach (var file in scan.Files) {
                if (file.Size >= largeThreshold)
                    largeFiles.Add(file);
                else
                    smallFiles.Add(file);
            }

            if (smallFiles.Count > 0) {
                await Parallel.ForEachAsync(
                    smallFiles,
                    new ParallelOptions {
                        MaxDegreeOfParallelism = parallelism,
                        CancellationToken = ct
                    },
                    (file, innerCt) => {
                        innerCt.ThrowIfCancellationRequested();
                        CopySingleFileWithOptions(
                            scan.SourceRoot, scan.DestinationRoot,
                            file, tracker, false, options);
                        return ValueTask.CompletedTask;
                    });
            }

            foreach (var file in largeFiles) {
                ct.ThrowIfCancellationRequested();
                CopySingleFileWithOptions(
                    scan.SourceRoot, scan.DestinationRoot,
                    file, tracker, unbuffered, options);
            }
        } else {
            // Non-USB source, USB Flash/SSD dest (no HDD): all files parallel, no unbuffered
            await Parallel.ForEachAsync(
                scan.Files,
                new ParallelOptions {
                    MaxDegreeOfParallelism = parallelism,
                    CancellationToken = ct
                },
                (file, innerCt) => {
                    innerCt.ThrowIfCancellationRequested();
                    CopySingleFileWithOptions(
                        scan.SourceRoot, scan.DestinationRoot,
                        file, tracker, false, options);
                    return ValueTask.CompletedTask;
                });
        }

        // Delete source only if no failures and not preserving source
        ct.ThrowIfCancellationRequested();
        if (!options.PreserveSource && FailedCount == 0) {
            Directory.Delete(scan.SourceRoot, recursive: true);
        }
    }

    private void CopySingleFileWithOptions(string sourceRoot, string destRoot,
        FileEntry file, ProgressTracker tracker, bool useUnbuffered, MoveOptions options) {
        var src = Path.Combine(sourceRoot, file.RelativePath);
        var dst = Path.Combine(destRoot, file.RelativePath);

        if (!options.Overwrite && File.Exists(dst)) {
            RecordSkippedExisting(file.RelativePath);
            tracker.AddBytes(file.Size);
            tracker.ReportFileComplete();
            return;
        }

        try {
            CopySingleFile(src, dst, file.RelativePath, file.Size, tracker, useUnbuffered, options.Overwrite);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) when (!options.TerminateOnError) {
            RecordFailure(file.RelativePath, ex.Message);
            tracker.ReportFileComplete();
        }
    }

    public async Task MoveStreaming(StreamingScan scan, ProgressTracker tracker, MoveOptions options, CancellationToken ct) {
        // Directories are created by the scanner as they're discovered —
        // no pre-creation needed here.

        // Strategy: consider both source and destination drive types
        bool eitherUsb = scan.IsSourceUsb || scan.IsDestUsb;
        bool eitherHdd = scan.IsSourceUsbHdd || scan.IsDestUsbHdd;
        bool useUsbCopier = scan.IsSourceUsb;
        bool serialLarge = eitherHdd || !eitherUsb;
        int parallelism = eitherUsb ? 3 : Math.Clamp(Environment.ProcessorCount, 2, 16);
        bool unbuffered = !eitherUsb;

        if (useUsbCopier) {
            await CopyUsbFiles(scan.Files.ReadAllAsync(ct), scan.SourceRoot, scan.DestinationRoot,
                serialLarge, parallelism, tracker, options, ct);
        } else if (serialLarge) {
            // Local/network source with serial large files
            const long largeThreshold = 100L * 1024 * 1024;
            var largeFiles = new List<FileEntry>();

            await Parallel.ForEachAsync(
                FilterLargeFiles(scan.Files.ReadAllAsync(ct), largeFiles, largeThreshold),
                new ParallelOptions {
                    MaxDegreeOfParallelism = parallelism,
                    CancellationToken = ct
                },
                (file, innerCt) => {
                    innerCt.ThrowIfCancellationRequested();
                    CopySingleFileWithOptions(
                        scan.SourceRoot, scan.DestinationRoot,
                        file, tracker, false, options);
                    return ValueTask.CompletedTask;
                });

            // Process buffered large files sequentially
            foreach (var file in largeFiles) {
                ct.ThrowIfCancellationRequested();
                CopySingleFileWithOptions(
                    scan.SourceRoot, scan.DestinationRoot,
                    file, tracker, unbuffered, options);
            }
        } else {
            // Non-USB source, USB Flash/SSD dest (no HDD): all files parallel, no unbuffered
            await Parallel.ForEachAsync(
                scan.Files.ReadAllAsync(ct),
                new ParallelOptions {
                    MaxDegreeOfParallelism = parallelism,
                    CancellationToken = ct
                },
                (file, innerCt) => {
                    innerCt.ThrowIfCancellationRequested();
                    CopySingleFileWithOptions(
                        scan.SourceRoot, scan.DestinationRoot,
                        file, tracker, false, options);
                    return ValueTask.CompletedTask;
                });
        }

        // Delete source only if no failures and not preserving source
        ct.ThrowIfCancellationRequested();
        if (!options.PreserveSource && FailedCount == 0)
            Directory.Delete(scan.SourceRoot, recursive: true);
    }

    private async Task CopyUsbFiles(
        IEnumerable<FileEntry> files, string sourceRoot, string destRoot,
        bool serialLarge, int parallelism, ProgressTracker tracker, MoveOptions options, CancellationToken ct) {
        if (serialLarge) {
            const long largeThreshold = 100L * 1024 * 1024;
            var smallFiles = new List<FileEntry>();
            var largeFiles = new List<FileEntry>();
            foreach (var file in files) {
                if (file.Size >= largeThreshold) largeFiles.Add(file);
                else smallFiles.Add(file);
            }

            await Parallel.ForEachAsync(smallFiles,
                new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = ct },
                async (file, innerCt) => await CopyUsbFile(sourceRoot, destRoot, file, tracker, options, innerCt));

            foreach (var file in largeFiles) {
                ct.ThrowIfCancellationRequested();
                await CopyUsbFile(sourceRoot, destRoot, file, tracker, options, ct);
            }
        } else {
            await Parallel.ForEachAsync(files,
                new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = ct },
                async (file, innerCt) => await CopyUsbFile(sourceRoot, destRoot, file, tracker, options, innerCt));
        }
    }

    private async Task CopyUsbFiles(
        IAsyncEnumerable<FileEntry> files, string sourceRoot, string destRoot,
        bool serialLarge, int parallelism, ProgressTracker tracker, MoveOptions options, CancellationToken ct) {
        if (serialLarge) {
            // Serial large files to avoid head thrashing on USB HDD
            const long largeThreshold = 100L * 1024 * 1024;
            var largeFiles = new List<FileEntry>();

            await Parallel.ForEachAsync(
                FilterLargeFiles(files, largeFiles, largeThreshold),
                new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = ct },
                async (file, innerCt) => await CopyUsbFile(
                    sourceRoot, destRoot, file, tracker, options, innerCt));

            foreach (var file in largeFiles) {
                ct.ThrowIfCancellationRequested();
                await CopyUsbFile(sourceRoot, destRoot, file, tracker, options, ct);
            }
        } else {
            await Parallel.ForEachAsync(
                files,
                new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = ct },
                async (file, innerCt) => await CopyUsbFile(
                    sourceRoot, destRoot, file, tracker, options, innerCt));
        }
    }

    private async Task CopyUsbFile(
        string sourceRoot, string destRoot,
        FileEntry file, ProgressTracker tracker, MoveOptions options, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        var src = Path.Combine(sourceRoot, file.RelativePath);
        var dst = Path.Combine(destRoot, file.RelativePath);

        if (!options.Overwrite && File.Exists(dst)) {
            RecordSkippedExisting(file.RelativePath);
            tracker.AddBytes(file.Size);
            tracker.ReportFileComplete();
            return;
        }

        try {
            await UsbFileCopier.CopyFileAsync(src, dst, file.RelativePath, file.Size, tracker, ct);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) when (!options.TerminateOnError) {
            RecordFailure(file.RelativePath, ex.Message);
            tracker.AddBytes(file.Size - tracker.CurrentFileBytes);
            tracker.ReportFileComplete();
        }
    }

    /// <summary>
    /// Yields small files (below threshold) and buffers large files for later sequential processing.
    /// Used by both CopyFileEx and UsbFileCopier paths when serial large file handling is needed.
    /// </summary>
    private static async IAsyncEnumerable<FileEntry> FilterLargeFiles(
        IAsyncEnumerable<FileEntry> source,
        List<FileEntry> largeBuffer,
        long threshold,
        [EnumeratorCancellation] CancellationToken ct = default) {
        await foreach (var file in source.WithCancellation(ct)) {
            if (file.Size >= threshold)
                largeBuffer.Add(file);
            else
                yield return file;
        }
    }

    private void RecordFailure(string relativePath, string reason) {
        Interlocked.Increment(ref _failedCount);
        lock (_failedFiles) _failedFiles.Add((relativePath, reason));
    }

    private void RecordSkippedExisting(string relativePath) {
        lock (_skippedExisting) _skippedExisting.Add(relativePath);
    }

    private void CopySingleFile(string sourceFile, string destFile, string relativePath, long fileSize,
        ProgressTracker tracker, bool useUnbuffered, bool overwrite = false) {
        tracker.SetCurrentFile(relativePath, fileSize);
        long previousBytes = 0;

        // Must keep delegate alive for the duration of the P/Invoke call
        NativeMethods.CopyProgressResult callback(
    long totalFileSize, long totalBytesTransferred,
    long streamSize, long streamBytesTransferred,
    uint dwStreamNumber, NativeMethods.CopyProgressCallbackReason dwCallbackReason,
    nint hSource, nint hDest, nint lpData) {
            long delta = totalBytesTransferred - previousBytes;
            previousBytes = totalBytesTransferred;

            if (delta > 0)
                tracker.AddBytes(delta);

            tracker.SetCurrentFileProgress(totalBytesTransferred);

            if (Volatile.Read(ref _cancelFlag) != 0)
                return NativeMethods.CopyProgressResult.PROGRESS_CANCEL;

            return NativeMethods.CopyProgressResult.PROGRESS_CONTINUE;
        }

        var flags = overwrite
            ? (NativeMethods.CopyFileFlags)0
            : NativeMethods.CopyFileFlags.COPY_FILE_FAIL_IF_EXISTS;
        if (useUnbuffered)
            flags |= NativeMethods.CopyFileFlags.COPY_FILE_NO_BUFFERING;

        bool success = NativeMethods.CopyFileEx(
            sourceFile, destFile, callback, IntPtr.Zero, ref _cancelFlag, flags);

        if (!success) {
            int error = Marshal.GetLastWin32Error();
            if (error == 1235 || IsCancelled) // ERROR_REQUEST_ABORTED
                throw new OperationCanceledException("Copy cancelled by user.");
            throw new IOException($"CopyFileEx failed for '{sourceFile}': Win32 error {error}");
        }

        tracker.ReportFileComplete();
    }
}
