using System.Runtime.InteropServices;

namespace FastMove;

internal sealed class FileMover {
    private int _cancelFlag;

    public void RequestCancel() => Interlocked.Exchange(ref _cancelFlag, 1);

    public bool IsCancelled => Volatile.Read(ref _cancelFlag) != 0;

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

    public async Task MoveCrossVolume(ScanResult scan, ProgressTracker tracker, CancellationToken ct) {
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
                    await UsbFileCopier.CopyFileAsync(
                        Path.Combine(scan.SourceRoot, file.RelativePath),
                        Path.Combine(scan.DestinationRoot, file.RelativePath),
                        file.Size,
                        tracker,
                        innerCt);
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
                        CopySingleFile(
                            Path.Combine(scan.SourceRoot, file.RelativePath),
                            Path.Combine(scan.DestinationRoot, file.RelativePath),
                            file.Size,
                            tracker,
                            useUnbuffered: false);
                        return ValueTask.CompletedTask;
                    });
            }

            // Copy large files sequentially with unbuffered I/O
            foreach (var file in largeFiles) {
                ct.ThrowIfCancellationRequested();
                CopySingleFile(
                    Path.Combine(scan.SourceRoot, file.RelativePath),
                    Path.Combine(scan.DestinationRoot, file.RelativePath),
                    file.Size,
                    tracker,
                    useUnbuffered: true);
            }
        }

        // All copies succeeded - delete source
        ct.ThrowIfCancellationRequested();
        Directory.Delete(scan.SourceRoot, recursive: true);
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
