namespace FastMove.Tests;

public class MoveOptionsTests {
    [Fact]
    public void Default_AllFalse() {
        var opts = MoveOptions.Default;
        Assert.False(opts.SkipSystemFiles);
        Assert.False(opts.SkipHiddenFiles);
        Assert.False(opts.TerminateOnError);
        Assert.False(opts.PreserveSource);
        Assert.False(opts.Overwrite);
    }

    [Fact]
    public void Properties_CanBeSet() {
        var opts = new MoveOptions {
            SkipSystemFiles = true,
            SkipHiddenFiles = true,
            TerminateOnError = true,
            PreserveSource = true,
            Overwrite = true
        };
        Assert.True(opts.SkipSystemFiles);
        Assert.True(opts.SkipHiddenFiles);
        Assert.True(opts.TerminateOnError);
        Assert.True(opts.PreserveSource);
        Assert.True(opts.Overwrite);
    }
}
