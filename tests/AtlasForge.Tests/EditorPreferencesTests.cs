namespace AtlasForge.Tests;

public class EditorPreferencesTests
{
    static (bool, bool, bool) Read(string path)
    {
        var saved = new PluginPreferences(path);
        return (saved.Get("Labels", true), saved.Get("Nodes", true), saved.Get("Snap", true));
    }

    [Fact]
    public void EveryCombinationSurvivesSavingAndRestarting()
    {
        var dir = Directory.CreateTempSubdirectory();
        var path = Path.Combine(dir.FullName, "preferences.json");
        try
        {
            Assert.Equal((true, true, true), Read(path));
            for (int mask = 0; mask < 8; mask++)
            {
                var settings = ((mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0);
                var store = new PluginPreferences(path);
                Assert.Null(store.Set("Labels", settings.Item1));
                Assert.Null(store.Set("Nodes", settings.Item2));
                Assert.Null(store.Set("Snap", settings.Item3));
                Assert.Equal(settings, Read(path));
            }
        }
        finally
        {
            File.Delete(path);
            dir.Delete();
        }
    }

    [Theory]
    [InlineData("broken", true)]
    [InlineData("null", true)]
    [InlineData("{}", true)]
    [InlineData("""{"Nodes":false}""", false)]
    [InlineData("""{"Nodes":"invalid"}""", true)]
    public void MissingOrInvalidSettingsUseEnabledDefaults(string json, bool nodes)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json);
            Assert.Equal((true, nodes, true), Read(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
