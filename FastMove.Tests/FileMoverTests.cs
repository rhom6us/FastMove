namespace FastMove.Tests;

public class FileMoverTests {
    [Fact]
    public void IsSameVolume_SameDrive_ReturnsTrue() {
        Assert.True(FileMover.IsSameVolume(@"C:\folder1", @"C:\folder2"));
    }

    [Fact]
    public void IsSameVolume_DifferentDrive_ReturnsFalse() {
        Assert.False(FileMover.IsSameVolume(@"C:\folder1", @"D:\folder2"));
    }

    [Fact]
    public void IsSameVolume_CaseInsensitive() {
        Assert.True(FileMover.IsSameVolume(@"c:\folder1", @"C:\folder2"));
    }

    [Fact]
    public void RequestCancel_SetsFlag() {
        var mover = new FileMover();
        Assert.False(mover.IsCancelled);

        mover.RequestCancel();
        Assert.True(mover.IsCancelled);
    }

    [Fact]
    public void MoveSameVolume_MovesDirectory() {
        var tempBase = Path.Combine(Path.GetTempPath(), "fastmove_test_" + Guid.NewGuid().ToString("N"));
        var src = Path.Combine(tempBase, "source");
        var dst = Path.Combine(tempBase, "destination");

        try {
            Directory.CreateDirectory(src);
            File.WriteAllText(Path.Combine(src, "test.txt"), "hello");

            FileMover.MoveSameVolume(src, dst);

            Assert.False(Directory.Exists(src));
            Assert.True(Directory.Exists(dst));
            Assert.Equal("hello", File.ReadAllText(Path.Combine(dst, "test.txt")));
        } finally {
            if (Directory.Exists(tempBase))
                Directory.Delete(tempBase, true);
        }
    }

    [Fact]
    public void MoveSameVolume_CreatesParentDirectory() {
        var tempBase = Path.Combine(Path.GetTempPath(), "fastmove_test_" + Guid.NewGuid().ToString("N"));
        var src = Path.Combine(tempBase, "source");
        var dst = Path.Combine(tempBase, "nested", "deep", "destination");

        try {
            Directory.CreateDirectory(src);
            File.WriteAllText(Path.Combine(src, "test.txt"), "data");

            FileMover.MoveSameVolume(src, dst);

            Assert.True(Directory.Exists(dst));
            Assert.Equal("data", File.ReadAllText(Path.Combine(dst, "test.txt")));
        } finally {
            if (Directory.Exists(tempBase))
                Directory.Delete(tempBase, true);
        }
    }
}
