namespace FastMove.Tests;

public class OverwriteTests : IDisposable {
    private readonly string _tempBase;

    public OverwriteTests() {
        _tempBase = Path.Combine(Path.GetTempPath(), "fastmove_overwrite_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempBase);
    }

    public void Dispose() {
        if (Directory.Exists(_tempBase))
            Directory.Delete(_tempBase, true);
    }

    [Fact]
    public async Task Default_SkipsExistingFilesAtDestination() {
        var src = Path.Combine(_tempBase, "src");
        Directory.CreateDirectory(src);
        File.WriteAllBytes(Path.Combine(src, "file.bin"), new byte[1024]);

        var dst = Path.Combine(_tempBase, "dst");
        Directory.CreateDirectory(dst);
        // Pre-create with different content
        var originalContent = new byte[] { 1, 2, 3 };
        File.WriteAllBytes(Path.Combine(dst, "file.bin"), originalContent);

        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();

        await mover.MoveCrossVolume(scan, tracker, MoveOptions.Default, CancellationToken.None);

        // File should be skipped, not overwritten
        Assert.Equal(0, mover.FailedCount);
        Assert.Single(mover.SkippedExisting);
        // Original destination content should be preserved
        Assert.Equal(originalContent, File.ReadAllBytes(Path.Combine(dst, "file.bin")));
    }

    [Fact]
    public async Task Overwrite_OverwritesExistingFiles() {
        var src = Path.Combine(_tempBase, "src2");
        Directory.CreateDirectory(src);
        var newContent = new byte[1024];
        Random.Shared.NextBytes(newContent);
        File.WriteAllBytes(Path.Combine(src, "file.bin"), newContent);

        var dst = Path.Combine(_tempBase, "dst2");
        Directory.CreateDirectory(dst);
        File.WriteAllBytes(Path.Combine(dst, "file.bin"), new byte[] { 1, 2, 3 });

        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();
        var options = new MoveOptions { Overwrite = true };

        await mover.MoveCrossVolume(scan, tracker, options, CancellationToken.None);

        Assert.Equal(0, mover.FailedCount);
        Assert.Empty(mover.SkippedExisting);
        // Content should be overwritten
        Assert.Equal(newContent, File.ReadAllBytes(Path.Combine(dst, "file.bin")));
    }

    [Fact]
    public async Task MergeIntoExistingDestination_Works() {
        var src = Path.Combine(_tempBase, "src3");
        Directory.CreateDirectory(src);
        File.WriteAllBytes(Path.Combine(src, "new_file.bin"), new byte[512]);
        Directory.CreateDirectory(Path.Combine(src, "subdir"));
        File.WriteAllBytes(Path.Combine(src, "subdir", "nested.bin"), new byte[256]);

        var dst = Path.Combine(_tempBase, "dst3");
        Directory.CreateDirectory(dst);
        // Destination already has some content
        File.WriteAllBytes(Path.Combine(dst, "existing.bin"), new byte[128]);

        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();

        await mover.MoveCrossVolume(scan, tracker, MoveOptions.Default, CancellationToken.None);

        Assert.Equal(0, mover.FailedCount);
        // New files merged into existing destination
        Assert.True(File.Exists(Path.Combine(dst, "new_file.bin")));
        Assert.True(File.Exists(Path.Combine(dst, "subdir", "nested.bin")));
        // Existing file at destination is still there
        Assert.True(File.Exists(Path.Combine(dst, "existing.bin")));
    }
}
