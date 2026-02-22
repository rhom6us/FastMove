namespace FastMove.Tests;

public class StreamingScanTests : IDisposable {
    private readonly string _tempDir;

    public StreamingScanTests() {
        _tempDir = Path.Combine(Path.GetTempPath(), "fastmove_ss_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose() {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    [Fact]
    public async Task ScanStreaming_EmptyDirectory_ProducesZeroFiles() {
        var tracker = new ProgressTracker();
        var scan = FileScanner.ScanStreaming(_tempDir, @"C:\fake", MoveOptions.Default, tracker, CancellationToken.None);

        var files = new List<FileEntry>();
        await foreach (var f in scan.Files.ReadAllAsync())
            files.Add(f);

        await scan.Completion;

        Assert.Empty(files);
        Assert.Equal(0, tracker.TotalBytes);
        Assert.Equal(0, tracker.TotalFiles);
    }

    [Fact]
    public async Task ScanStreaming_WithFiles_StreamsAllFiles() {
        File.WriteAllBytes(Path.Combine(_tempDir, "a.bin"), new byte[1024]);
        File.WriteAllBytes(Path.Combine(_tempDir, "b.bin"), new byte[2048]);

        var tracker = new ProgressTracker();
        var scan = FileScanner.ScanStreaming(_tempDir, @"C:\fake", MoveOptions.Default, tracker, CancellationToken.None);

        var files = new List<FileEntry>();
        await foreach (var f in scan.Files.ReadAllAsync())
            files.Add(f);

        await scan.Completion;

        Assert.Equal(2, files.Count);
        Assert.Equal(3072, tracker.TotalBytes);
        Assert.Equal(2, tracker.TotalFiles);
    }

    [Fact]
    public async Task ScanStreaming_DirectoriesPopulatedAfterCompletion() {
        Directory.CreateDirectory(Path.Combine(_tempDir, "sub1"));
        Directory.CreateDirectory(Path.Combine(_tempDir, "sub2"));

        var destDir = Path.Combine(Path.GetTempPath(), "fastmove_ss_dst_" + Guid.NewGuid().ToString("N"));
        try {
            var tracker = new ProgressTracker();
            var scan = FileScanner.ScanStreaming(_tempDir, destDir, MoveOptions.Default, tracker, CancellationToken.None);

            await foreach (var _ in scan.Files.ReadAllAsync()) { }
            await scan.Completion;

            // Directories populated after completion
            Assert.Equal(2, scan.Directories.Count);
            Assert.Contains("sub1", scan.Directories);
            Assert.Contains("sub2", scan.Directories);

            // Directories created at destination by scanner
            Assert.True(Directory.Exists(Path.Combine(destDir, "sub1")));
            Assert.True(Directory.Exists(Path.Combine(destDir, "sub2")));
        } finally {
            if (Directory.Exists(destDir)) Directory.Delete(destDir, true);
        }
    }

    [Fact]
    public async Task ScanStreaming_ToScanResult_MatchesSyncScan() {
        Directory.CreateDirectory(Path.Combine(_tempDir, "sub"));
        File.WriteAllBytes(Path.Combine(_tempDir, "root.bin"), new byte[100]);
        File.WriteAllBytes(Path.Combine(_tempDir, "sub", "child.bin"), new byte[200]);

        var syncScan = FileScanner.Scan(_tempDir, @"C:\fake", CancellationToken.None);

        var tracker = new ProgressTracker();
        var streaming = FileScanner.ScanStreaming(_tempDir, @"C:\fake", MoveOptions.Default, tracker, CancellationToken.None);

        // Drain channel
        await foreach (var _ in streaming.Files.ReadAllAsync()) { }
        await streaming.Completion;

        var result = streaming.ToScanResult(tracker);

        Assert.Equal(syncScan.FileCount, result.FileCount);
        Assert.Equal(syncScan.TotalBytes, result.TotalBytes);
        Assert.Equal(syncScan.Directories.Count, result.Directories.Count);
    }

    [Fact]
    public async Task ScanStreaming_SkippedFilesRecorded() {
        File.WriteAllBytes(Path.Combine(_tempDir, "normal.bin"), new byte[100]);
        var hidden = Path.Combine(_tempDir, "hidden.bin");
        File.WriteAllBytes(hidden, new byte[200]);
        File.SetAttributes(hidden, FileAttributes.Hidden);

        var options = new MoveOptions { AttributesToSkip = FileAttributes.Hidden };
        var tracker = new ProgressTracker();
        var scan = FileScanner.ScanStreaming(_tempDir, @"C:\fake", options, tracker, CancellationToken.None);

        await foreach (var _ in scan.Files.ReadAllAsync()) { }
        await scan.Completion;

        var result = scan.ToScanResult(tracker);

        Assert.Equal(1, result.FileCount);
        Assert.Equal(1, result.SkippedCount);
        Assert.Equal("Hidden", result.SkippedFiles[0].Reason);
    }

    [Fact]
    public async Task ScanStreaming_ToScanResult_PropagatesIsSourceUsbHdd() {
        File.WriteAllBytes(Path.Combine(_tempDir, "file.bin"), new byte[100]);

        var tracker = new ProgressTracker();
        var scan = FileScanner.ScanStreaming(_tempDir, @"C:\fake", MoveOptions.Default, tracker, CancellationToken.None);

        await foreach (var _ in scan.Files.ReadAllAsync()) { }
        await scan.Completion;

        var result = scan.ToScanResult(tracker);

        // Local temp dir should not be USB HDD
        Assert.Equal(scan.IsSourceUsbHdd, result.IsSourceUsbHdd);
        Assert.False(result.IsSourceUsbHdd);

        // Dest USB flags should also propagate
        Assert.Equal(scan.IsDestUsb, result.IsDestUsb);
        Assert.Equal(scan.IsDestUsbHdd, result.IsDestUsbHdd);
    }

    [Fact]
    public async Task ScanStreaming_TrackerTotalsGrowAsFilesDiscovered() {
        File.WriteAllBytes(Path.Combine(_tempDir, "a.bin"), new byte[500]);
        File.WriteAllBytes(Path.Combine(_tempDir, "b.bin"), new byte[700]);

        var tracker = new ProgressTracker();
        var scan = FileScanner.ScanStreaming(_tempDir, @"C:\fake", MoveOptions.Default, tracker, CancellationToken.None);

        long totalSeen = 0;
        await foreach (var file in scan.Files.ReadAllAsync()) {
            // By the time we read a file, totals should include at least that file
            totalSeen += file.Size;
            Assert.True(tracker.TotalBytes >= totalSeen);
            Assert.True(tracker.TotalFiles >= 1);
        }

        await scan.Completion;
        Assert.Equal(1200, tracker.TotalBytes);
        Assert.Equal(2, tracker.TotalFiles);
    }
}
