namespace FastMove.Tests;

public class ErrorHandlingTests : IDisposable {
    private readonly string _tempBase;

    public ErrorHandlingTests() {
        _tempBase = Path.Combine(Path.GetTempPath(), "fastmove_err_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempBase);
    }

    public void Dispose() {
        if (Directory.Exists(_tempBase))
            Directory.Delete(_tempBase, true);
    }

    [Fact]
    public async Task Default_SkipsExistingFilesAndContinues() {
        var src = Path.Combine(_tempBase, "src");
        Directory.CreateDirectory(src);

        File.WriteAllBytes(Path.Combine(src, "good.bin"), new byte[1024]);
        File.WriteAllBytes(Path.Combine(src, "also_good.bin"), new byte[512]);

        var dst = Path.Combine(_tempBase, "dst");
        Directory.CreateDirectory(dst);
        // Pre-create one destination file — should be skipped by default
        File.WriteAllBytes(Path.Combine(dst, "good.bin"), new byte[1]);

        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();

        await mover.MoveCrossVolume(scan, tracker, MoveOptions.Default, CancellationToken.None);

        // good.bin should be skipped (already exists), not failed
        Assert.Equal(0, mover.FailedCount);
        Assert.Single(mover.SkippedExisting);
        Assert.Contains("good.bin", mover.SkippedExisting[0]);

        // The other file should have been copied
        Assert.True(File.Exists(Path.Combine(dst, "also_good.bin")));

        // Source should be deleted since there were no failures (skips are not failures)
        Assert.False(Directory.Exists(src));
    }

    [Fact]
    public async Task TerminateOnError_ThrowsOnRealFailure() {
        var src = Path.Combine(_tempBase, "src2");
        Directory.CreateDirectory(src);
        File.WriteAllBytes(Path.Combine(src, "file.bin"), new byte[1024]);

        var dst = Path.Combine(_tempBase, "dst2");
        Directory.CreateDirectory(dst);
        // Lock destination file so overwrite fails
        File.WriteAllBytes(Path.Combine(dst, "file.bin"), new byte[1]);
        using var lockStream = new FileStream(
            Path.Combine(dst, "file.bin"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();
        var options = new MoveOptions { TerminateOnError = true, Overwrite = true };

        await Assert.ThrowsAsync<IOException>(
            () => mover.MoveCrossVolume(scan, tracker, options, CancellationToken.None));
    }

    [Fact]
    public async Task Default_AllSucceed_DeletesSource() {
        var src = Path.Combine(_tempBase, "src3");
        Directory.CreateDirectory(src);
        File.WriteAllBytes(Path.Combine(src, "a.bin"), new byte[512]);
        File.WriteAllBytes(Path.Combine(src, "b.bin"), new byte[512]);

        var dst = Path.Combine(_tempBase, "dst3");
        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();

        await mover.MoveCrossVolume(scan, tracker, MoveOptions.Default, CancellationToken.None);

        Assert.Equal(0, mover.FailedCount);
        Assert.False(Directory.Exists(src)); // source deleted when no errors
    }

    [Fact]
    public async Task Default_PreservesSourceOnFailure() {
        var src = Path.Combine(_tempBase, "src4");
        Directory.CreateDirectory(src);
        File.WriteAllBytes(Path.Combine(src, "file.bin"), new byte[512]);

        var dst = Path.Combine(_tempBase, "dst4");
        Directory.CreateDirectory(dst);

        // Lock destination file to cause a real copy failure
        File.WriteAllBytes(Path.Combine(dst, "file.bin"), new byte[1]);
        using var lockStream = new FileStream(
            Path.Combine(dst, "file.bin"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();
        // Overwrite=true to attempt the copy (skip won't trigger), which will fail due to lock
        var options = new MoveOptions { Overwrite = true };

        await mover.MoveCrossVolume(scan, tracker, options, CancellationToken.None);

        Assert.Equal(1, mover.FailedCount);
        Assert.True(Directory.Exists(src)); // source preserved because of failure
    }
}
