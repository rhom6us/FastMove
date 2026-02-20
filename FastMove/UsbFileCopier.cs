namespace FastMove;

/// <summary>
/// Double-buffered async file copier optimized for USB/removable source drives.
/// Uses 1 MB buffers, SequentialScan read-ahead, and destination pre-allocation
/// to keep the USB bus saturated without disabling OS buffering.
/// </summary>
internal static class UsbFileCopier {
    private const int BufferSize = 1024 * 1024; // 1 MB

    public static async Task CopyFileAsync(
        string sourceFile, string destFile, long fileSize,
        ProgressTracker tracker, CancellationToken ct) {
        tracker.SetCurrentFile(Path.GetFileName(sourceFile), fileSize);

        if (fileSize == 0) {
            // Handle empty files - just create them
            await using var fs = File.Create(destFile);
            tracker.ReportFileComplete();
            return;
        }

        using var sourceHandle = File.OpenHandle(
            sourceFile,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            FileOptions.SequentialScan | FileOptions.Asynchronous);

        using var destHandle = File.OpenHandle(
            destFile,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            FileOptions.Asynchronous);

        // Pre-allocate destination to avoid fragmentation
        RandomAccess.SetLength(destHandle, fileSize);

        var bufferA = new byte[BufferSize];
        var bufferB = new byte[BufferSize];
        long sourceOffset = 0;
        long destOffset = 0;

        // Read first chunk
        int bytesRead = await RandomAccess.ReadAsync(
            sourceHandle, bufferA.AsMemory(), sourceOffset, ct);
        sourceOffset += bytesRead;

        while (bytesRead > 0) {
            ct.ThrowIfCancellationRequested();

            // Start writing current buffer, and reading into next buffer concurrently
            var writeTask = RandomAccess.WriteAsync(
                destHandle, bufferA.AsMemory(0, bytesRead), destOffset, ct);
            long writtenBytes = bytesRead;
            destOffset += bytesRead;

            // Read next chunk into bufferB while write is in progress
            var readTask = sourceOffset < fileSize
                ? RandomAccess.ReadAsync(sourceHandle, bufferB.AsMemory(), sourceOffset, ct)
                : ValueTask.FromResult(0);

            await writeTask;
            tracker.AddBytes(writtenBytes);
            tracker.SetCurrentFileProgress(destOffset);

            bytesRead = await readTask;
            sourceOffset += bytesRead;

            // Swap buffers
            (bufferA, bufferB) = (bufferB, bufferA);
        }

        tracker.ReportFileComplete();
    }
}
