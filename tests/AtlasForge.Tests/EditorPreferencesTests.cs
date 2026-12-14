namespace AtlasForge.Tests;

public class EditorPreferencesTests
{
    [Fact]
    public void EveryCombinationSurvivesSavingAndRestarting()
    {
        var dir = Directory.CreateTempSubdirectory();
        var path = Path.Combine(dir.FullName, "preferences.json");
        try
        {
            Assert.Equal(new EditorPreferences(true, true, true), EditorPreferences.Load(path));
            for (int mask = 0; mask < 8; mask++)
            {
                var settings = new EditorPreferences((mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0);
                Assert.Null(settings.Save(path));
                Assert.Equal(settings, EditorPreferences.Load(path));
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
            Assert.Equal(new EditorPreferences(true, nodes, true), EditorPreferences.Load(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
