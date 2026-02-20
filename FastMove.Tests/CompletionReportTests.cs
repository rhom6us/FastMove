namespace FastMove.Tests;

public class CompletionReportTests : IDisposable {
    private readonly string _tempBase;

    public CompletionReportTests() {
        _tempBase = Path.Combine(Path.GetTempPath(), "fastmove_report_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempBase);
    }

    public void Dispose() {
        if (Directory.Exists(_tempBase))
            Directory.Delete(_tempBase, true);
    }

    [Fact]
    public async Task Report_IncludesFailedFilesWithReasons() {
        var src = Path.Combine(_tempBase, "src");
        Directory.CreateDirectory(src);
        File.WriteAllBytes(Path.Combine(src, "file.bin"), new byte[512]);

        var dst = Path.Combine(_tempBase, "dst");
        Directory.CreateDirectory(dst);
        // Lock destination to cause failure
        File.WriteAllBytes(Path.Combine(dst, "file.bin"), new byte[1]);
        using var lockStream = new FileStream(
            Path.Combine(dst, "file.bin"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();
        var options = new MoveOptions { Overwrite = true };

        await mover.MoveCrossVolume(scan, tracker, options, CancellationToken.None);

        var report = new CompletionReport(scan, mover, options, TimeSpan.FromSeconds(1));
        var text = report.GenerateText();

        Assert.Contains("Failed files (1):", text);
        Assert.Contains("file.bin", text);
        Assert.Equal("moved with errors", report.Action);
    }

    [Fact]
    public async Task Report_IncludesSkippedFilesWithReasons() {
        var src = Path.Combine(_tempBase, "src2");
        Directory.CreateDirectory(src);
        File.WriteAllBytes(Path.Combine(src, "existing.bin"), new byte[512]);

        var hidden = Path.Combine(src, "hidden.bin");
        File.WriteAllBytes(hidden, new byte[256]);
        File.SetAttributes(hidden, FileAttributes.Hidden);

        var dst = Path.Combine(_tempBase, "dst2");
        Directory.CreateDirectory(dst);
        File.WriteAllBytes(Path.Combine(dst, "existing.bin"), new byte[1]);

        var options = new MoveOptions { AttributesToSkip = FileAttributes.Hidden };
        var scan = FileScanner.Scan(src, dst, options, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();

        await mover.MoveCrossVolume(scan, tracker, options, CancellationToken.None);

        var report = new CompletionReport(scan, mover, options, TimeSpan.FromSeconds(1));
        var text = report.GenerateText();

        // Scanner skipped hidden.bin, mover skipped existing.bin
        Assert.Contains("Skipped files (2):", text);
        Assert.Contains("Hidden", text);
        Assert.Contains("already exists at destination", text);
    }

    [Fact]
    public async Task Report_ReflectsCorrectAction_Moved() {
        var src = Path.Combine(_tempBase, "src3");
        Directory.CreateDirectory(src);
        File.WriteAllBytes(Path.Combine(src, "file.bin"), new byte[512]);

        var dst = Path.Combine(_tempBase, "dst3");
        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();

        await mover.MoveCrossVolume(scan, tracker, MoveOptions.Default, CancellationToken.None);

        var report = new CompletionReport(scan, mover, MoveOptions.Default, TimeSpan.FromSeconds(1));
        Assert.Equal("moved", report.Action);
    }

    [Fact]
    public async Task Report_ReflectsCorrectAction_Copied() {
        var src = Path.Combine(_tempBase, "src4");
        Directory.CreateDirectory(src);
        File.WriteAllBytes(Path.Combine(src, "file.bin"), new byte[512]);

        var dst = Path.Combine(_tempBase, "dst4");
        var scan = FileScanner.Scan(src, dst, CancellationToken.None);
        var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
        var mover = new FileMover();
        var options = new MoveOptions { PreserveSource = true };

        await mover.MoveCrossVolume(scan, tracker, options, CancellationToken.None);

        var report = new CompletionReport(scan, mover, options, TimeSpan.FromSeconds(1));
        Assert.Equal("copied", report.Action);
    }
}
