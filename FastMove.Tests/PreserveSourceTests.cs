namespace FastMove.Tests;

public class PreserveSourceTests : IDisposable {
    private readonly string _tempBase;

    public PreserveSourceTests() {
        _tempBase = Path.Combine(Path.GetTempPath(), "fastmove_preserve_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempBase);
    }

    public void Dispose() {
        if (Directory.Exists(_tempBase))
            Directory.Delete(_tempBase, true);
    }

    [Fact]
    public async Task PreserveSource_CopiesFilesAndKeepsSource() {
        var src = Path.Combine(_tempBase, "src");
        Directory.CreateDirectory(src);
        var data = new byte[2048];
        Random.Shared.NextBytes(data);
        File.WriteAllBytes(Path.Combine(src, "file.bin"), data);

        var dst = Path.Combine(_tempBase, "dst");
        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();
        var options = new MoveOptions { PreserveSource = true };

        await mover.MoveCrossVolume(scan, tracker, options, CancellationToken.None);

        // Destination should have the file
        Assert.True(File.Exists(Path.Combine(dst, "file.bin")));
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(dst, "file.bin")));

        // Source should still exist
        Assert.True(Directory.Exists(src));
        Assert.True(File.Exists(Path.Combine(src, "file.bin")));
    }

    [Fact]
    public async Task PreserveSource_SameVolumePath_CopiesInsteadOfRename() {
        // When PreserveSource is used on same volume, we can't use rename (it would move).
        // The MoveCommand handles this by falling through to cross-volume copy logic.
        // Here we test the FileMover directly with PreserveSource.
        var src = Path.Combine(_tempBase, "src2");
        var sub = Path.Combine(src, "subdir");
        Directory.CreateDirectory(sub);
        File.WriteAllBytes(Path.Combine(src, "root.bin"), new byte[512]);
        File.WriteAllBytes(Path.Combine(sub, "nested.bin"), new byte[256]);

        var dst = Path.Combine(_tempBase, "dst2");
        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();
        var options = new MoveOptions { PreserveSource = true };

        await mover.MoveCrossVolume(scan, tracker, options, CancellationToken.None);

        // Both source and destination should exist
        Assert.True(Directory.Exists(src));
        Assert.True(File.Exists(Path.Combine(src, "root.bin")));
        Assert.True(File.Exists(Path.Combine(sub, "nested.bin")));

        Assert.True(Directory.Exists(dst));
        Assert.True(File.Exists(Path.Combine(dst, "root.bin")));
        Assert.True(File.Exists(Path.Combine(dst, "subdir", "nested.bin")));
    }
}
