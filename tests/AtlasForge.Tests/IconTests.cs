namespace AtlasForge.Tests;

public class IconTests
{
    [Fact]
    public void AllEmbeddedIconsContainPathData()
    {
        const string prefix = "AtlasForge.Icons.";
        var names = typeof(IconAssets)
            .Assembly.GetManifestResourceNames()
            .Where(n =>
                n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(".svg", StringComparison.Ordinal)
            )
            .Select(n => n[prefix.Length..^4])
            .ToArray();
        Assert.Contains("brand", names);
        foreach (var tool in new[] { "Point", "Way", "Area" })
            Assert.Contains(tool.ToLowerInvariant(), names);
        foreach (var name in names)
            Assert.False(string.IsNullOrWhiteSpace(IconAssets.ReadPath(name)), name);
    }

    [Fact]
    public void MissingIconIsIdentifiedByFileName()
    {
        var error = Assert.Throws<FileNotFoundException>(() => IconAssets.ReadPath("missing-icon"));
        Assert.Contains("missing-icon.svg", error.Message);
    }
}
