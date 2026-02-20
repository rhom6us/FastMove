namespace FastMove.Tests;

public class ContinueOnErrorTests : IDisposable {
    private readonly string _tempBase;

    public ContinueOnErrorTests() {
        _tempBase = Path.Combine(Path.GetTempPath(), "fastmove_err_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempBase);
    }

    public void Dispose() {
        if (Directory.Exists(_tempBase))
            Directory.Delete(_tempBase, true);
    }

    [Fact]
    public async Task ContinueOnError_SkipsFailedFileAndContinues() {
        var src = Path.Combine(_tempBase, "src");
        Directory.CreateDirectory(src);

        File.WriteAllBytes(Path.Combine(src, "good.bin"), new byte[1024]);
        File.WriteAllBytes(Path.Combine(src, "also_good.bin"), new byte[512]);

        var dst = Path.Combine(_tempBase, "dst");
        Directory.CreateDirectory(dst);
        // Pre-create one destination file to cause COPY_FILE_FAIL_IF_EXISTS error
        File.WriteAllBytes(Path.Combine(dst, "good.bin"), new byte[1]);

        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();
        var options = new MoveOptions { ContinueOnError = true };

        await mover.MoveCrossVolume(scan, tracker, options, CancellationToken.None);

        // One file should have failed (good.bin already exists at dest)
        Assert.Equal(1, mover.FailedCount);
        Assert.Contains("good.bin", mover.FailedFiles[0]);

        // The other file should have been copied
        Assert.True(File.Exists(Path.Combine(dst, "also_good.bin")));

        // Source should NOT be deleted since there were failures
        Assert.True(Directory.Exists(src));
    }

    [Fact]
    public async Task WithoutContinueOnError_ThrowsOnFailure() {
        var src = Path.Combine(_tempBase, "src2");
        Directory.CreateDirectory(src);
        File.WriteAllBytes(Path.Combine(src, "file.bin"), new byte[1024]);

        var dst = Path.Combine(_tempBase, "dst2");
        Directory.CreateDirectory(dst);
        // Pre-create destination file to cause error
        File.WriteAllBytes(Path.Combine(dst, "file.bin"), new byte[1]);

        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();

        await Assert.ThrowsAsync<IOException>(
            () => mover.MoveCrossVolume(scan, tracker, MoveOptions.Default, CancellationToken.None));
    }

    [Fact]
    public async Task ContinueOnError_AllSucceed_DeletesSource() {
        var src = Path.Combine(_tempBase, "src3");
        Directory.CreateDirectory(src);
        File.WriteAllBytes(Path.Combine(src, "a.bin"), new byte[512]);
        File.WriteAllBytes(Path.Combine(src, "b.bin"), new byte[512]);

        var dst = Path.Combine(_tempBase, "dst3");
        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();
        var options = new MoveOptions { ContinueOnError = true };

        await mover.MoveCrossVolume(scan, tracker, options, CancellationToken.None);

        Assert.Equal(0, mover.FailedCount);
        Assert.False(Directory.Exists(src)); // source deleted when no errors
    }

    [Fact]
    public async Task CopyOnFail_PreservesSourceOnFailure() {
        var src = Path.Combine(_tempBase, "src4");
        Directory.CreateDirectory(src);
        File.WriteAllBytes(Path.Combine(src, "file.bin"), new byte[512]);

        var dst = Path.Combine(_tempBase, "dst4");
        Directory.CreateDirectory(dst);
        // Pre-create to cause failure
        File.WriteAllBytes(Path.Combine(dst, "file.bin"), new byte[1]);

        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();
        var options = new MoveOptions { ContinueOnError = true, CopyOnFail = true };

        await mover.MoveCrossVolume(scan, tracker, options, CancellationToken.None);

        Assert.Equal(1, mover.FailedCount);
        Assert.True(Directory.Exists(src)); // source preserved
    }
}
