namespace FastMove.Tests;

/// <summary>
/// Integration tests that exercise the USB code path in FileMover.MoveCrossVolume
/// by creating ScanResults with IsSourceUsb = true.
/// </summary>
public class UsbCrossVolumeMoveTests : IDisposable {
    private readonly string _tempBase;

    public UsbCrossVolumeMoveTests() {
        _tempBase = Path.Combine(Path.GetTempPath(), "usb_cross_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempBase);
    }

    public void Dispose() {
        if (Directory.Exists(_tempBase))
            Directory.Delete(_tempBase, true);
    }

    private ScanResult ScanAsUsb(string src, string dst) {
        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        // Force the USB path regardless of actual drive type
        return new ScanResult {
            SourceRoot = scan.SourceRoot,
            DestinationRoot = scan.DestinationRoot,
            Files = scan.Files,
            Directories = scan.Directories,
            TotalBytes = scan.TotalBytes,
            FileCount = scan.FileCount,
            LargeFileCount = scan.LargeFileCount,
            IsSourceUsb = true,
            IsDestUsb = scan.IsDestUsb,
            IsDestUsbHdd = scan.IsDestUsbHdd
        };
    }

    [Fact]
    public async Task UsbPath_CopiesAllFilesAndDeletesSource() {
        var src = Path.Combine(_tempBase, "src");
        Directory.CreateDirectory(src);
        File.WriteAllBytes(Path.Combine(src, "a.bin"), new byte[1024]);
        File.WriteAllBytes(Path.Combine(src, "b.bin"), new byte[2048]);

        var dst = Path.Combine(_tempBase, "dst");
        var scan = ScanAsUsb(src, dst);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();

        await mover.MoveCrossVolume(scan, tracker, CancellationToken.None);

        Assert.True(File.Exists(Path.Combine(dst, "a.bin")));
        Assert.True(File.Exists(Path.Combine(dst, "b.bin")));
        Assert.False(Directory.Exists(src)); // source deleted
        Assert.Equal(2, tracker.FilesCopied);
    }

    [Fact]
    public async Task UsbPath_PreservesDirectoryStructure() {
        var src = Path.Combine(_tempBase, "src2");
        Directory.CreateDirectory(Path.Combine(src, "sub", "deep"));
        File.WriteAllBytes(Path.Combine(src, "root.bin"), new byte[512]);
        File.WriteAllBytes(Path.Combine(src, "sub", "mid.bin"), new byte[512]);
        File.WriteAllBytes(Path.Combine(src, "sub", "deep", "leaf.bin"), new byte[512]);

        var dst = Path.Combine(_tempBase, "dst2");
        var scan = ScanAsUsb(src, dst);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();

        await mover.MoveCrossVolume(scan, tracker, CancellationToken.None);

        Assert.True(File.Exists(Path.Combine(dst, "root.bin")));
        Assert.True(File.Exists(Path.Combine(dst, "sub", "mid.bin")));
        Assert.True(File.Exists(Path.Combine(dst, "sub", "deep", "leaf.bin")));
    }

    [Fact]
    public async Task UsbPath_CancellationLeavesSourceIntact() {
        var src = Path.Combine(_tempBase, "src3");
        Directory.CreateDirectory(src);
        // Create enough files that cancellation can interrupt
        for (int i = 0; i < 20; i++)
            File.WriteAllBytes(Path.Combine(src, $"f{i}.bin"), new byte[64 * 1024]);

        var dst = Path.Combine(_tempBase, "dst3");
        var scan = ScanAsUsb(src, dst);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();

        var cts = new CancellationTokenSource();
        cts.Cancel(); // pre-cancel

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => mover.MoveCrossVolume(scan, tracker, cts.Token));

        // Source should still exist since we cancelled before completion
        Assert.True(Directory.Exists(src));
    }
}
