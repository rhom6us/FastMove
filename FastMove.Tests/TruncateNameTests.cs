namespace FastMove.Tests;

public class TruncateNameTests {
    [Fact]
    public void ShortName_ReturnedAsIs() {
        var result = ProgressDisplay.TruncateName("file.txt", 45);
        Assert.Equal("file.txt", result);
    }

    [Fact]
    public void ExactLength_ReturnedAsIs() {
        var name = new string('a', 10);
        var result = ProgressDisplay.TruncateName(name, 10);
        Assert.Equal(name, result);
    }

    [Fact]
    public void LongName_IsTruncatedWithEllipsis() {
        var name = "this_is_a_very_long_filename_that_exceeds_limit.bin";
        var result = ProgressDisplay.TruncateName(name, 20);

        Assert.StartsWith("...", result);
        Assert.Equal(20, result.Length);
    }

    [Fact]
    public void SpecialMarkupChars_AreEscaped() {
        var result = ProgressDisplay.TruncateName("[bold]test[/]", 45);
        // Spectre.Console Markup.Escape doubles brackets: [ → [[
        Assert.Contains("[[bold]]", result);
        Assert.Contains("[[/]]", result);
    }
}
