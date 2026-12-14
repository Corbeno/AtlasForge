namespace AtlasForge.Tests;

public class TagTextTests
{
    [Fact]
    public void PasteHandlesMixedLineEndingsAndEqualsInValues()
    {
        Assert.Null(
            TagText.Parse(
                "name=Maple & Pine\r\n\naddr:city=Ankeny\nwebsite=https://test.example/?x=1&y=2",
                out var tags
            )
        );
        Assert.Equal(3, tags.Count);
        Assert.Equal("Ankeny", tags["addr:city"]);
        Assert.Equal("https://test.example/?x=1&y=2", tags["website"]);
    }

    [Fact]
    public void FormattingPreservesSpecialCharactersAndMultilineValues()
    {
        var tags = new Dictionary<string, string>
        {
            ["note"] = "a\nb\r\nc\\d\\n",
            ["name:fr"] = "Café",
            ["custom=key"] = "a=b",
        };
        Assert.Null(TagText.Parse(TagText.Format(tags), out var restored));
        Assert.Equal(tags.OrderBy(t => t.Key), restored.OrderBy(t => t.Key));
        Assert.Null(TagText.Parse("", out var empty));
        Assert.Empty(empty);
    }

    [Theory]
    [InlineData("name=First\nname=Second")]
    [InlineData("name=First\nmissing")]
    [InlineData("name=First\n=value")]
    [InlineData("name=First\nkey=   ")]
    public void InvalidLinesIdentifyTheirLocation(string text) =>
        Assert.Contains("Line 2", TagText.Parse(text, out _));

    [Fact]
    public void TagLengthsAreChecked()
    {
        string max = new('a', MapDefaults.MaxTagLength);
        Assert.Null(TagText.Parse(max + "=" + max, out _));
        Assert.NotNull(TagText.Parse(max + "x=value", out _));
        Assert.NotNull(TagText.Parse("key=" + max + "x", out _));
    }
}
