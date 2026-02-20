namespace FastMove.Tests;

public class MoveOptionsTests {
    [Fact]
    public void Default_AllFalse() {
        var opts = MoveOptions.Default;
        Assert.Equal(0, (int)opts.AttributesToSkip);
        Assert.True(opts.IgnoreInaccessible);
        Assert.False(opts.TerminateOnError);
        Assert.False(opts.PreserveSource);
        Assert.False(opts.Overwrite);
    }

    [Fact]
    public void Properties_CanBeSet() {
        var opts = new MoveOptions {
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            IgnoreInaccessible = false,
            TerminateOnError = true,
            PreserveSource = true,
            Overwrite = true
        };
        Assert.Equal(FileAttributes.Hidden | FileAttributes.System, opts.AttributesToSkip);
        Assert.False(opts.IgnoreInaccessible);
        Assert.True(opts.TerminateOnError);
        Assert.True(opts.PreserveSource);
        Assert.True(opts.Overwrite);
    }
}
