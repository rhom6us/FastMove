namespace FastMove.Tests;

public class FormatBytesTests {
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1.00 KB")]
    [InlineData(1536, "1.50 KB")]
    [InlineData(1048576, "1.00 MB")]
    [InlineData(1572864, "1.50 MB")]
    [InlineData(1073741824, "1.00 GB")]
    [InlineData(1099511627776, "1.00 TB")]
    public void FormatBytes_FormatsCorrectly(long bytes, string expected) {
        Assert.Equal(expected, ProgressDisplay.FormatBytes(bytes));
    }

    [Fact]
    public void FormatBytes_LargeGB_FormatsCorrectly() {
        // 5.25 GB
        long bytes = (long)(5.25 * (1L << 30));
        Assert.Equal("5.25 GB", ProgressDisplay.FormatBytes(bytes));
    }
}
