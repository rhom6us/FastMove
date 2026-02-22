namespace FastMove.Tests;

public class UsbFileCopierTests : IDisposable {
    private readonly string _tempBase;

    public UsbFileCopierTests() {
        _tempBase = Path.Combine(Path.GetTempPath(), "usbcopier_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempBase);
    }

    public void Dispose() {
        if (Directory.Exists(_tempBase))
            Directory.Delete(_tempBase, true);
    }

    [Fact]
    public async Task CopiesSmallFileCorrectly() {
        var src = Path.Combine(_tempBase, "small.bin");
        var dst = Path.Combine(_tempBase, "small_copy.bin");
        var data = new byte[4096];
        new Random(1).NextBytes(data);
        File.WriteAllBytes(src, data);

        var tracker = new ProgressTracker(data.Length, 1);
        await UsbFileCopier.CopyFileAsync(src, dst, Path.GetFileName(src), data.Length, tracker, CancellationToken.None);

        Assert.True(File.Exists(dst));
        Assert.Equal(data, File.ReadAllBytes(dst));
        Assert.Equal(1, tracker.FilesCopied);
    }

    [Fact]
    public async Task CopiesLargeFileCorrectly() {
        var src = Path.Combine(_tempBase, "large.bin");
        var dst = Path.Combine(_tempBase, "large_copy.bin");
        // 3 MB — spans multiple 1 MB buffers
        var data = new byte[3 * 1024 * 1024];
        new Random(2).NextBytes(data);
        File.WriteAllBytes(src, data);

        var tracker = new ProgressTracker(data.Length, 1);
        await UsbFileCopier.CopyFileAsync(src, dst, Path.GetFileName(src), data.Length, tracker, CancellationToken.None);

        Assert.True(File.Exists(dst));
        Assert.Equal(data, File.ReadAllBytes(dst));
    }

    [Fact]
    public async Task CopiesEmptyFile() {
        var src = Path.Combine(_tempBase, "empty.bin");
        var dst = Path.Combine(_tempBase, "empty_copy.bin");
        File.WriteAllBytes(src, Array.Empty<byte>());

        var tracker = new ProgressTracker(0, 1);
        await UsbFileCopier.CopyFileAsync(src, dst, Path.GetFileName(src), 0, tracker, CancellationToken.None);

        Assert.True(File.Exists(dst));
        Assert.Equal(0, new FileInfo(dst).Length);
        Assert.Equal(1, tracker.FilesCopied);
    }

    [Fact]
    public async Task CopiesExactBufferBoundaryFile() {
        var src = Path.Combine(_tempBase, "boundary.bin");
        var dst = Path.Combine(_tempBase, "boundary_copy.bin");
        // Exactly 1 MB — one full buffer
        var data = new byte[1024 * 1024];
        new Random(3).NextBytes(data);
        File.WriteAllBytes(src, data);

        var tracker = new ProgressTracker(data.Length, 1);
        await UsbFileCopier.CopyFileAsync(src, dst, Path.GetFileName(src), data.Length, tracker, CancellationToken.None);

        Assert.Equal(data, File.ReadAllBytes(dst));
    }

    [Fact]
    public async Task ReportsProgressBytes() {
        var src = Path.Combine(_tempBase, "progress.bin");
        var dst = Path.Combine(_tempBase, "progress_copy.bin");
        var data = new byte[2 * 1024 * 1024];
        new Random(4).NextBytes(data);
        File.WriteAllBytes(src, data);

        var tracker = new ProgressTracker(data.Length, 1);
        await UsbFileCopier.CopyFileAsync(src, dst, Path.GetFileName(src), data.Length, tracker, CancellationToken.None);

        Assert.Equal(data.Length, tracker.BytesCopied);
    }

    [Fact]
    public async Task CancellationStopsCopy() {
        var src = Path.Combine(_tempBase, "cancel.bin");
        var dst = Path.Combine(_tempBase, "cancel_copy.bin");
        // 10 MB file — enough for cancellation to interrupt
        var data = new byte[10 * 1024 * 1024];
        new Random(5).NextBytes(data);
        File.WriteAllBytes(src, data);

        var cts = new CancellationTokenSource();
        cts.Cancel(); // pre-cancel

        var tracker = new ProgressTracker(data.Length, 1);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => UsbFileCopier.CopyFileAsync(src, dst, Path.GetFileName(src), data.Length, tracker, cts.Token));
    }

    [Fact]
    public async Task CopiesFileWithNonMultipleOfBufferSize() {
        var src = Path.Combine(_tempBase, "odd.bin");
        var dst = Path.Combine(_tempBase, "odd_copy.bin");
        // 1.5 MB — not a multiple of 1 MB buffer
        var data = new byte[1024 * 1024 + 512 * 1024];
        new Random(6).NextBytes(data);
        File.WriteAllBytes(src, data);

        var tracker = new ProgressTracker(data.Length, 1);
        await UsbFileCopier.CopyFileAsync(src, dst, Path.GetFileName(src), data.Length, tracker, CancellationToken.None);

        Assert.Equal(data, File.ReadAllBytes(dst));
    }
}
