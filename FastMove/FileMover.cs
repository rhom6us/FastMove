using System.Runtime.InteropServices;

namespace FastMove;

internal sealed class FileMover {
    private int _cancelFlag;
    private int _failedCount;
    private readonly List<string> _failedFiles = new();

    public void RequestCancel() => Interlocked.Exchange(ref _cancelFlag, 1);

    public bool IsCancelled => Volatile.Read(ref _cancelFlag) != 0;

    public int FailedCount => Volatile.Read(ref _failedCount);

    public IReadOnlyList<string> FailedFiles {
        get { lock (_failedFiles) return _failedFiles.ToList(); }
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

        if (scan.IsSourceUsb) {
            // USB/removable source: use buffered async pipeline with reduced parallelism
            await Parallel.ForEachAsync(
                scan.Files,
                new ParallelOptions {
                    MaxDegreeOfParallelism = 3,
                    CancellationToken = ct
                },
                async (file, innerCt) => {
                    innerCt.ThrowIfCancellationRequested();
                    var src = Path.Combine(scan.SourceRoot, file.RelativePath);
                    var dst = Path.Combine(scan.DestinationRoot, file.RelativePath);
                    try {
                        await UsbFileCopier.CopyFileAsync(src, dst, file.Size, tracker, innerCt);
                    } catch (OperationCanceledException) {
                        throw;
                    } catch (Exception) when (options.ContinueOnError) {
                        RecordFailure(file.RelativePath);
                        tracker.AddBytes(file.Size - tracker.CurrentFileBytes);
                        tracker.ReportFileComplete();
                    }
                });
        } else {
            // Local/network source: CopyFileEx with unbuffered I/O for large files
            const long largeThreshold = 100L * 1024 * 1024;
            var largeFiles = new List<FileEntry>();
            var smallFiles = new List<FileEntry>();

            foreach (var file in scan.Files) {
                if (file.Size >= largeThreshold)
                    largeFiles.Add(file);
                else
                    smallFiles.Add(file);
            }

            // Copy small files in parallel
            if (smallFiles.Count > 0) {
                var parallelism = Math.Clamp(Environment.ProcessorCount, 2, 16);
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

            // Copy large files sequentially with unbuffered I/O
            foreach (var file in largeFiles) {
                ct.ThrowIfCancellationRequested();
                CopySingleFileWithOptions(
                    scan.SourceRoot, scan.DestinationRoot,
                    file, tracker, true, options);
            }
        }

        // Delete source only if no failures, or if not continuing on error
        ct.ThrowIfCancellationRequested();
        if (FailedCount == 0) {
            Directory.Delete(scan.SourceRoot, recursive: true);
        } else if (options.CopyOnFail) {
            // Copy-on-fail mode: don't delete source when there were errors
        }
    }

    private void CopySingleFileWithOptions(string sourceRoot, string destRoot,
        FileEntry file, ProgressTracker tracker, bool useUnbuffered, MoveOptions options) {
        var src = Path.Combine(sourceRoot, file.RelativePath);
        var dst = Path.Combine(destRoot, file.RelativePath);
        try {
            CopySingleFile(src, dst, file.Size, tracker, useUnbuffered);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception) when (options.ContinueOnError) {
            RecordFailure(file.RelativePath);
            tracker.ReportFileComplete();
        }
    }

    private void RecordFailure(string relativePath) {
        Interlocked.Increment(ref _failedCount);
        lock (_failedFiles) _failedFiles.Add(relativePath);
    }

    private void CopySingleFile(string sourceFile, string destFile, long fileSize,
        ProgressTracker tracker, bool useUnbuffered) {
        tracker.SetCurrentFile(Path.GetFileName(sourceFile), fileSize);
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

        var flags = NativeMethods.CopyFileFlags.COPY_FILE_FAIL_IF_EXISTS;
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
