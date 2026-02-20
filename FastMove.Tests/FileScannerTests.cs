namespace FastMove.Tests;

public class FileScannerTests {
    [Fact]
    public void Scan_EmptyDirectory_ReturnsZeroCounts() {
        var tempDir = Path.Combine(Path.GetTempPath(), "fastmove_scan_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try {
            var result = FileScanner.Scan(tempDir, @"C:\fake_dest", CancellationToken.None);

            Assert.Equal(0, result.FileCount);
            Assert.Equal(0, result.TotalBytes);
            Assert.Empty(result.Files);
            Assert.Empty(result.Directories);
        } finally {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void Scan_WithFiles_CountsCorrectly() {
        var tempDir = Path.Combine(Path.GetTempPath(), "fastmove_scan_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try {
            File.WriteAllBytes(Path.Combine(tempDir, "a.bin"), new byte[1024]);
            File.WriteAllBytes(Path.Combine(tempDir, "b.bin"), new byte[2048]);

            var result = FileScanner.Scan(tempDir, @"C:\fake_dest", CancellationToken.None);

            Assert.Equal(2, result.FileCount);
            Assert.Equal(3072, result.TotalBytes);
            Assert.Equal(tempDir, result.SourceRoot);
            Assert.Equal(@"C:\fake_dest", result.DestinationRoot);
        } finally {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void Scan_WithSubdirectories_CollectsAll() {
        var tempDir = Path.Combine(Path.GetTempPath(), "fastmove_scan_" + Guid.NewGuid().ToString("N"));
        var sub1 = Path.Combine(tempDir, "sub1");
        var sub2 = Path.Combine(tempDir, "sub1", "nested");
        Directory.CreateDirectory(sub1);
        Directory.CreateDirectory(sub2);

        try {
            File.WriteAllBytes(Path.Combine(tempDir, "root.bin"), new byte[100]);
            File.WriteAllBytes(Path.Combine(sub1, "child.bin"), new byte[200]);
            File.WriteAllBytes(Path.Combine(sub2, "deep.bin"), new byte[300]);

            var result = FileScanner.Scan(tempDir, @"C:\fake_dest", CancellationToken.None);

            Assert.Equal(3, result.FileCount);
            Assert.Equal(600, result.TotalBytes);
            Assert.Equal(2, result.Directories.Count);
            Assert.Contains("sub1", result.Directories);
            Assert.Contains(Path.Combine("sub1", "nested"), result.Directories);
        } finally {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void Scan_RelativePathsAreCorrect() {
        var tempDir = Path.Combine(Path.GetTempPath(), "fastmove_scan_" + Guid.NewGuid().ToString("N"));
        var sub = Path.Combine(tempDir, "folder");
        Directory.CreateDirectory(sub);

        try {
            File.WriteAllBytes(Path.Combine(sub, "file.bin"), new byte[50]);

            var result = FileScanner.Scan(tempDir, @"C:\fake_dest", CancellationToken.None);

            var entry = Assert.Single(result.Files);
            Assert.Equal(Path.Combine("folder", "file.bin"), entry.RelativePath);
            Assert.Equal(50, entry.Size);
        } finally {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void Scan_RespecsCancellation() {
        var tempDir = Path.Combine(Path.GetTempPath(), "fastmove_scan_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try {
            var cts = new CancellationTokenSource();
            cts.Cancel();

            // With cancelled token and no files, the directory enumeration should complete
            // but if there were subdirectories, it would throw
            var sub = Path.Combine(tempDir, "sub");
            Directory.CreateDirectory(sub);

            Assert.Throws<OperationCanceledException>(() =>
                FileScanner.Scan(tempDir, @"C:\fake_dest", cts.Token));
        } finally {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void Scan_LargeFileCount_IsCorrect() {
        var tempDir = Path.Combine(Path.GetTempPath(), "fastmove_scan_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try {
            // Create a small file (not large)
            File.WriteAllBytes(Path.Combine(tempDir, "small.bin"), new byte[1024]);

            var result = FileScanner.Scan(tempDir, @"C:\fake_dest", CancellationToken.None);

            Assert.Equal(0, result.LargeFileCount);
        } finally {
            Directory.Delete(tempDir, true);
        }
    }
}
