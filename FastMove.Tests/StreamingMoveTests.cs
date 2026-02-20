namespace FastMove.Tests;

public class StreamingMoveTests : IDisposable {
    private readonly string _tempBase;

    public StreamingMoveTests() {
        _tempBase = Path.Combine(Path.GetTempPath(), "fastmove_sm_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempBase);
    }

    public void Dispose() {
        if (Directory.Exists(_tempBase))
            Directory.Delete(_tempBase, true);
    }

    [Fact]
    public async Task MoveStreaming_CopiesAllFilesAndDeletesSource() {
        var src = Path.Combine(_tempBase, "src");
        var dst = Path.Combine(_tempBase, "dst");
        Directory.CreateDirectory(Path.Combine(src, "sub"));

        var data1 = new byte[4096];
        var data2 = new byte[2048];
        Random.Shared.NextBytes(data1);
        Random.Shared.NextBytes(data2);
        File.WriteAllBytes(Path.Combine(src, "file1.bin"), data1);
        File.WriteAllBytes(Path.Combine(src, "sub", "file2.bin"), data2);

        var tracker = new ProgressTracker();
        var scan = FileScanner.ScanStreaming(src, dst, MoveOptions.Default, tracker, CancellationToken.None);
        var mover = new FileMover();

        await mover.MoveStreaming(scan, tracker, MoveOptions.Default, CancellationToken.None);
        await scan.Completion;

        Assert.False(Directory.Exists(src));
        Assert.True(File.Exists(Path.Combine(dst, "file1.bin")));
        Assert.True(File.Exists(Path.Combine(dst, "sub", "file2.bin")));
        Assert.Equal(data1, File.ReadAllBytes(Path.Combine(dst, "file1.bin")));
        Assert.Equal(data2, File.ReadAllBytes(Path.Combine(dst, "sub", "file2.bin")));
        Assert.Equal(2, tracker.FilesCopied);
        Assert.Equal(tracker.TotalBytes, tracker.BytesCopied);
    }

    [Fact]
    public async Task MoveStreaming_PreservesDirectoryStructure() {
        var src = Path.Combine(_tempBase, "src");
        var dst = Path.Combine(_tempBase, "dst");
        Directory.CreateDirectory(Path.Combine(src, "a", "b", "c"));
        Directory.CreateDirectory(Path.Combine(src, "x"));
        File.WriteAllBytes(Path.Combine(src, "a", "b", "c", "deep.txt"), new byte[64]);
        File.WriteAllBytes(Path.Combine(src, "x", "side.txt"), new byte[32]);

        var tracker = new ProgressTracker();
        var scan = FileScanner.ScanStreaming(src, dst, MoveOptions.Default, tracker, CancellationToken.None);
        var mover = new FileMover();

        await mover.MoveStreaming(scan, tracker, MoveOptions.Default, CancellationToken.None);
        await scan.Completion;

        Assert.True(Directory.Exists(Path.Combine(dst, "a", "b", "c")));
        Assert.True(Directory.Exists(Path.Combine(dst, "x")));
        Assert.True(File.Exists(Path.Combine(dst, "a", "b", "c", "deep.txt")));
        Assert.True(File.Exists(Path.Combine(dst, "x", "side.txt")));
    }

    [Fact]
    public async Task MoveStreaming_EmptySubdirectories_AreCreated() {
        var src = Path.Combine(_tempBase, "src");
        var dst = Path.Combine(_tempBase, "dst");
        Directory.CreateDirectory(Path.Combine(src, "empty_dir"));
        File.WriteAllBytes(Path.Combine(src, "root.bin"), new byte[128]);

        var tracker = new ProgressTracker();
        var scan = FileScanner.ScanStreaming(src, dst, MoveOptions.Default, tracker, CancellationToken.None);
        var mover = new FileMover();

        await mover.MoveStreaming(scan, tracker, MoveOptions.Default, CancellationToken.None);
        await scan.Completion;

        Assert.True(Directory.Exists(Path.Combine(dst, "empty_dir")));
    }

    [Fact]
    public async Task MoveStreaming_Cancellation_LeavesSourceIntact() {
        var src = Path.Combine(_tempBase, "src");
        var dst = Path.Combine(_tempBase, "dst");
        Directory.CreateDirectory(src);
        for (int i = 0; i < 20; i++)
            File.WriteAllBytes(Path.Combine(src, $"file{i}.bin"), new byte[1024]);

        var tracker = new ProgressTracker();
        var cts = new CancellationTokenSource();
        cts.Cancel();

        var scan = FileScanner.ScanStreaming(src, dst, MoveOptions.Default, tracker, cts.Token);
        var mover = new FileMover();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => mover.MoveStreaming(scan, tracker, MoveOptions.Default, cts.Token));

        Assert.True(Directory.Exists(src));
    }

    [Fact]
    public async Task MoveStreaming_PreserveSource_DoesNotDeleteSource() {
        var src = Path.Combine(_tempBase, "src");
        var dst = Path.Combine(_tempBase, "dst");
        Directory.CreateDirectory(src);
        File.WriteAllBytes(Path.Combine(src, "file.bin"), new byte[512]);

        var options = new MoveOptions { PreserveSource = true };
        var tracker = new ProgressTracker();
        var scan = FileScanner.ScanStreaming(src, dst, options, tracker, CancellationToken.None);
        var mover = new FileMover();

        await mover.MoveStreaming(scan, tracker, options, CancellationToken.None);
        await scan.Completion;

        Assert.True(Directory.Exists(src));
        Assert.True(File.Exists(Path.Combine(dst, "file.bin")));
    }
}
