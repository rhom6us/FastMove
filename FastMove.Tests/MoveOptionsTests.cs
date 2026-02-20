namespace FastMove.Tests;

public class MoveOptionsTests {
    [Fact]
    public void Default_AllFalse() {
        var opts = MoveOptions.Default;
        Assert.False(opts.SkipSystemFiles);
        Assert.False(opts.SkipHiddenFiles);
        Assert.False(opts.ContinueOnError);
        Assert.False(opts.CopyOnFail);
    }

    [Fact]
    public void Properties_CanBeSet() {
        var opts = new MoveOptions {
            SkipSystemFiles = true,
            SkipHiddenFiles = true,
            ContinueOnError = true,
            CopyOnFail = true
        };
        Assert.True(opts.SkipSystemFiles);
        Assert.True(opts.SkipHiddenFiles);
        Assert.True(opts.ContinueOnError);
        Assert.True(opts.CopyOnFail);
    }
}
