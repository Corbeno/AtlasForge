namespace AtlasForge;

internal static class BundledPlugins
{
    internal static string Stage(string file)
    {
        using var stream = typeof(BundledPlugins).Assembly.GetManifestResourceStream(
            "AtlasForge.Shaders." + file
        ) ?? throw new InvalidDataException($"Missing shader {file}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    internal static void RegisterShader(
        PluginBuilder plugin,
        string id,
        [System.Runtime.CompilerServices.CallerFilePath] string path = ""
    )
    {
        string? directory = null;
#if DEBUG
        directory = Path.Combine(Path.GetDirectoryName(path)!, "Shaders");
#endif
        plugin.Shader(id, Stage(id + ".vert"), Stage(id + ".frag"), directory);
    }

    public static List<PluginEntry> Create()
    {
        var preferences = new MapPreferences();
        return
        [
            new("files", "OSM files", () => new FilesPlugin()),
            new("changes", "Unsaved changes", () => new ChangesPlugin()),
            new("live", "Live map downloads", () => new LivePlugin()),
            new("navigation", "Map navigation", () => new NavigationPlugin()),
            new("editing", "Geometry editor", () => new EditingPlugin(preferences)),
            new("tags", "Tag inspector", () => new TagsPlugin()),
            new("presets", "Tagging presets", () => new PresetsPlugin()),
            new("vector-map", "Vector map", () => new VectorMapPlugin()),
            new("display", "Labels and nodes", () => new DisplayPlugin(preferences)),
            new("imagery", "Satellite imagery", () => new ImageryPlugin()),
            new("shortcuts", "Keybind editor", () => new ShortcutsPlugin()),
        ];
    }
}
