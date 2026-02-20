namespace FastMove.Tests;

public class CrossVolumeMoveTests {
    [Fact]
    public async Task MoveCrossVolume_CopiesAllFilesAndDeletesSource() {
        var tempBase = Path.Combine(Path.GetTempPath(), "fastmove_xvol_" + Guid.NewGuid().ToString("N"));
        var src = Path.Combine(tempBase, "source");
        var dst = Path.Combine(tempBase, "dest");
        var sub = Path.Combine(src, "subdir");
        Directory.CreateDirectory(sub);

        try {
            var data1 = new byte[4096];
            var data2 = new byte[2048];
            Random.Shared.NextBytes(data1);
            Random.Shared.NextBytes(data2);

            File.WriteAllBytes(Path.Combine(src, "file1.bin"), data1);
            File.WriteAllBytes(Path.Combine(sub, "file2.bin"), data2);

            var scan = FileScanner.Scan(src, dst, CancellationToken.None);
            var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
            var mover = new FileMover();

            await mover.MoveCrossVolume(scan, tracker, CancellationToken.None);

            // Source should be deleted
            Assert.False(Directory.Exists(src));

            // Destination should have all files with correct content
            Assert.True(File.Exists(Path.Combine(dst, "file1.bin")));
            Assert.True(File.Exists(Path.Combine(dst, "subdir", "file2.bin")));
            Assert.Equal(data1, File.ReadAllBytes(Path.Combine(dst, "file1.bin")));
            Assert.Equal(data2, File.ReadAllBytes(Path.Combine(dst, "subdir", "file2.bin")));

            // Tracker should reflect completion
            Assert.Equal(scan.TotalBytes, tracker.BytesCopied);
            Assert.Equal(2, tracker.FilesCopied);
        } finally {
            if (Directory.Exists(tempBase))
                Directory.Delete(tempBase, true);
        }
    }

    [Fact]
    public async Task MoveCrossVolume_PreservesDirectoryStructure() {
        var tempBase = Path.Combine(Path.GetTempPath(), "fastmove_xvol_" + Guid.NewGuid().ToString("N"));
        var src = Path.Combine(tempBase, "source");
        var dst = Path.Combine(tempBase, "dest");

        Directory.CreateDirectory(Path.Combine(src, "a", "b", "c"));
        Directory.CreateDirectory(Path.Combine(src, "x"));

        try {
            File.WriteAllBytes(Path.Combine(src, "a", "b", "c", "deep.txt"), new byte[64]);
            File.WriteAllBytes(Path.Combine(src, "x", "side.txt"), new byte[32]);

            var scan = FileScanner.Scan(src, dst, CancellationToken.None);
            var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
            var mover = new FileMover();

            await mover.MoveCrossVolume(scan, tracker, CancellationToken.None);

            Assert.True(Directory.Exists(Path.Combine(dst, "a", "b", "c")));
            Assert.True(Directory.Exists(Path.Combine(dst, "x")));
            Assert.True(File.Exists(Path.Combine(dst, "a", "b", "c", "deep.txt")));
            Assert.True(File.Exists(Path.Combine(dst, "x", "side.txt")));
        } finally {
            if (Directory.Exists(tempBase))
                Directory.Delete(tempBase, true);
        }
    }

    [Fact]
    public async Task MoveCrossVolume_Cancellation_LeavesSourceIntact() {
        var tempBase = Path.Combine(Path.GetTempPath(), "fastmove_xvol_" + Guid.NewGuid().ToString("N"));
        var src = Path.Combine(tempBase, "source");
        var dst = Path.Combine(tempBase, "dest");
        Directory.CreateDirectory(src);

        try {
            // Create enough files that cancellation can trigger between them
            for (int i = 0; i < 20; i++)
                File.WriteAllBytes(Path.Combine(src, $"file{i}.bin"), new byte[1024]);

            var scan = FileScanner.Scan(src, dst, CancellationToken.None);
            var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
            var mover = new FileMover();

            var cts = new CancellationTokenSource();
            cts.Cancel(); // cancel immediately

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => mover.MoveCrossVolume(scan, tracker, cts.Token));

            // Source should still exist since we cancelled
            Assert.True(Directory.Exists(src));
        } finally {
            if (Directory.Exists(tempBase))
                Directory.Delete(tempBase, true);
        }
    }

    [Fact]
    public async Task MoveCrossVolume_EmptySubdirectories_AreCreated() {
        var tempBase = Path.Combine(Path.GetTempPath(), "fastmove_xvol_" + Guid.NewGuid().ToString("N"));
        var src = Path.Combine(tempBase, "source");
        var dst = Path.Combine(tempBase, "dest");

        Directory.CreateDirectory(Path.Combine(src, "empty_dir"));
        File.WriteAllBytes(Path.Combine(src, "root.bin"), new byte[128]);

        try {
            var scan = FileScanner.Scan(src, dst, CancellationToken.None);
            var tracker = new ProgressTracker(scan.TotalBytes, scan.FileCount);
            var mover = new FileMover();

            await mover.MoveCrossVolume(scan, tracker, CancellationToken.None);

            Assert.True(Directory.Exists(Path.Combine(dst, "empty_dir")));
        } finally {
            if (Directory.Exists(tempBase))
                Directory.Delete(tempBase, true);
        }
    }
}
