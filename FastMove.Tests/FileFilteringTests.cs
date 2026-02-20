namespace FastMove.Tests;

public class FileFilteringTests : IDisposable {
    private readonly string _tempDir;

    public FileFilteringTests() {
        _tempDir = Path.Combine(Path.GetTempPath(), "fastmove_filter_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose() {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    [Fact]
    public void SkipHidden_ExcludesHiddenFiles() {
        var normal = Path.Combine(_tempDir, "normal.bin");
        var hidden = Path.Combine(_tempDir, "hidden.bin");
        File.WriteAllBytes(normal, new byte[100]);
        File.WriteAllBytes(hidden, new byte[200]);
        File.SetAttributes(hidden, FileAttributes.Hidden);

        var options = new MoveOptions { AttributesToSkip = FileAttributes.Hidden };
        var result = FileScanner.Scan(_tempDir, @"C:\fake", options, CancellationToken.None);

        Assert.Equal(1, result.FileCount);
        Assert.Equal(100, result.TotalBytes);
        Assert.Equal(1, result.SkippedCount);
        Assert.Single(result.SkippedFiles);
        Assert.Equal("Hidden", result.SkippedFiles[0].Reason);
    }

    [Fact]
    public void SkipSystem_ExcludesSystemFiles() {
        var normal = Path.Combine(_tempDir, "normal.bin");
        var system = Path.Combine(_tempDir, "system.bin");
        File.WriteAllBytes(normal, new byte[100]);
        File.WriteAllBytes(system, new byte[200]);
        File.SetAttributes(system, FileAttributes.System);

        var options = new MoveOptions { AttributesToSkip = FileAttributes.System };
        var result = FileScanner.Scan(_tempDir, @"C:\fake", options, CancellationToken.None);

        Assert.Equal(1, result.FileCount);
        Assert.Equal(100, result.TotalBytes);
        Assert.Equal(1, result.SkippedCount);
        Assert.Single(result.SkippedFiles);
        Assert.Equal("System", result.SkippedFiles[0].Reason);
    }

    [Fact]
    public void SkipBoth_ExcludesHiddenAndSystem() {
        File.WriteAllBytes(Path.Combine(_tempDir, "normal.bin"), new byte[100]);
        var hidden = Path.Combine(_tempDir, "hidden.bin");
        var system = Path.Combine(_tempDir, "system.bin");
        File.WriteAllBytes(hidden, new byte[200]);
        File.WriteAllBytes(system, new byte[300]);
        File.SetAttributes(hidden, FileAttributes.Hidden);
        File.SetAttributes(system, FileAttributes.System);

        var options = new MoveOptions { AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        var result = FileScanner.Scan(_tempDir, @"C:\fake", options, CancellationToken.None);

        Assert.Equal(1, result.FileCount);
        Assert.Equal(100, result.TotalBytes);
        Assert.Equal(2, result.SkippedCount);
        Assert.Equal(2, result.SkippedFiles.Count);
    }

    [Fact]
    public void NoSkip_IncludesAll() {
        File.WriteAllBytes(Path.Combine(_tempDir, "normal.bin"), new byte[100]);
        var hidden = Path.Combine(_tempDir, "hidden.bin");
        File.WriteAllBytes(hidden, new byte[200]);
        File.SetAttributes(hidden, FileAttributes.Hidden);

        var result = FileScanner.Scan(_tempDir, @"C:\fake", MoveOptions.Default, CancellationToken.None);

        Assert.Equal(2, result.FileCount);
        Assert.Equal(0, result.SkippedCount);
        Assert.Empty(result.SkippedFiles);
    }

    [Fact]
    public void SkipHidden_ExcludesHiddenDirectories() {
        var sub = Path.Combine(_tempDir, "hidden_dir");
        Directory.CreateDirectory(sub);
        File.WriteAllBytes(Path.Combine(sub, "inside.bin"), new byte[100]);
        File.SetAttributes(sub, FileAttributes.Hidden | FileAttributes.Directory);

        var options = new MoveOptions { AttributesToSkip = FileAttributes.Hidden };
        var result = FileScanner.Scan(_tempDir, @"C:\fake", options, CancellationToken.None);

        Assert.Empty(result.Directories);
    }
}
