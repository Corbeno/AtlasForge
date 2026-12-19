namespace AtlasForge.Tests;

public sealed class FixturePlugin : IAtlasPlugin
{
    public void Configure(PluginBuilder p)
    {
        p.RemoveCommand("Open");
        p.Command("fixture", _ => { });
    }
}

public class PluginTests : IDisposable
{
    readonly DirectoryInfo temp = Directory.CreateTempSubdirectory();

    public void Dispose() => temp.Delete(true);

    [Fact]
    public void ImportedAssemblyRequiresExplicitEnableAndCanOverrideBundledCommands()
    {
        var store = new PluginStore(temp.FullName);
        using var dll = File.OpenRead(typeof(FixturePlugin).Assembly.Location);
        var item = store.Install(dll);
        Assert.False(item.Enabled);
        var first = new PluginRegistry();
        foreach (var plugin in new PluginStore(temp.FullName).Entries)
            first.Activate(plugin, temp.FullName);
        Assert.True(first.HasCommand("Open"));
        Assert.False(first.HasCommand("fixture"));
        Assert.Null(store.Toggle(item, true));
        var next = new PluginRegistry();
        var entries = new PluginStore(temp.FullName).Entries;
        foreach (var plugin in entries)
            next.Activate(plugin, temp.FullName);
        Assert.All(entries, p => Assert.Null(p.Error));
        Assert.True(next.HasCommand("fixture"));
        Assert.False(next.HasCommand("Open"));
        Assert.Null(store.Toggle(item, false));
        Assert.False(new PluginStore(temp.FullName).Entries.Last().Enabled);
    }

    [Fact]
    public void BaseCanStartWithoutAnyBundledContributions()
    {
        var store = new PluginStore(temp.FullName);
        foreach (var plugin in store.Entries)
            Assert.Null(store.Toggle(plugin, false));
        var registry = new PluginRegistry();
        foreach (var plugin in new PluginStore(temp.FullName).Entries)
            registry.Activate(plugin, temp.FullName);
        Assert.Empty(registry.CommandIds);
        Assert.All(Enum.GetValues<UiSlot>(), s => Assert.False(registry.Has(s)));
    }

    [Theory]
    [InlineData("files", UiSlot.HeaderLeft, "Open")]
    [InlineData("changes", UiSlot.Status, null)]
    [InlineData("live", UiSlot.HeaderRight, "Live")]
    [InlineData("navigation", UiSlot.Map, "World")]
    [InlineData("editing", UiSlot.Tools, "Point")]
    [InlineData("tags", UiSlot.Inspector, "Discard")]
    [InlineData("presets", UiSlot.Settings, "Preset")]
    [InlineData("shortcuts", UiSlot.Settings, null)]
    [InlineData("imagery", UiSlot.ViewMenu, null)]
    [InlineData("display", UiSlot.ViewMenu, null)]
    public void BundledPluginsRegisterIndependently(string id, UiSlot slot, string? command)
    {
        var entry = BundledPlugins.Create().Single(item => item.Id == id);
        var registry = new PluginRegistry();
        registry.Activate(entry, temp.FullName);
        Assert.Null(entry.Error);
        Assert.True(registry.Has(slot));
        Assert.False(registry.Find<IAtlasPlugin>()!.GetType().IsNested);
        if (command != null)
            Assert.True(registry.HasCommand(command));
        else
            Assert.Empty(registry.CommandIds);
        Assert.Equal(id == "tags", registry.Find<IEditBuffer>() != null);
        Assert.Equal(id == "presets", registry.Find<IPresetSource>() != null);
        Assert.Equal(id == "imagery", registry.Has(UiSlot.Attribution));
    }

    sealed class MenuPlugin : IAtlasPlugin
    {
        public bool Available;
        public readonly Shortcut Binding = new(
            "custom.run",
            "Custom",
            "Run",
            ShortcutScope.Editing,
            [new(Avalonia.Input.Key.F8)]
        );

        public void Configure(PluginBuilder p)
        {
            p.Command(Binding, _ => { });
            p.FeatureMenu(Binding.Id, "Run command", _ => Available);
            p.FeatureMenu("custom.missing", "Missing");
            p.Command("custom.other", _ => { });
            p.FeatureMenu("custom.other", "Other", order: 200);
        }
    }

    [Fact]
    public void FeatureMenuFiltersCommandsAndReadsLiveBindings()
    {
        var registry = new PluginRegistry();
        var plugin = new MenuPlugin();
        registry.Activate(new PluginEntry("menu", "Menu", () => plugin), temp.FullName);
        Assert.Empty(Assert.Single(registry.FeatureMenu(null!)).Keys);
        plugin.Available = true;
        Assert.Equal("F8", registry.FeatureMenu(null!).First().Keys);
        plugin.Binding.Set([new(Avalonia.Input.Key.F9)]);
        var items = registry.FeatureMenu(null!).ToArray();
        Assert.Equal(2, items.Length);
        Assert.Equal("F9", items[0].Keys);
    }

    sealed class CustomGraphics : IAtlasPlugin
    {
        public void Configure(PluginBuilder p)
        {
            p.Shader("line", "custom vertex", "custom fragment");
            p.RemoveRenderPass("imagery");
            p.RemoveRenderPass("fill");
            p.RenderPass("line", 42, () => throw new InvalidOperationException(), "line");
        }
    }

    [Fact]
    public void GraphicsRespectTogglesOverridesAndDeferredCreation()
    {
        var registry = new PluginRegistry();
        var plugins = BundledPlugins.Create();
        var vectors = plugins.Single(p => p.Id == "vector-map");
        vectors.Enabled = false;
        registry.Activate(vectors, temp.FullName);
        Assert.Empty(registry.Graphics().Shaders);
        Assert.Empty(registry.Graphics().Passes);
        vectors.Enabled = true;
        registry.Activate(vectors, temp.FullName);
        registry.Activate(plugins.Single(p => p.Id == "imagery"), temp.FullName);
        var original = registry.Graphics();
        Assert.IsType<FillPass>(original.Passes["fill"].Create());
        Assert.IsType<StrokePass>(original.Passes["line"].Create());
        Assert.IsType<ImageryPass>(original.Passes["imagery"].Create());
        Assert.Equal(3, original.Shaders.Count);
        registry.Activate(new PluginEntry("custom", "Custom", () => new CustomGraphics()), temp.FullName);
        var graphics = registry.Graphics();
        Assert.Equal(42, Assert.Single(graphics.Passes).Value.Order);
        Assert.Equal("custom vertex", graphics.Shaders["line"].Last().Vertex);
        Assert.Equal(original.Shaders["line"].Single(), graphics.Shaders["line"].First());
    }

    sealed class PendingForm : IAtlasPlugin, IEditBuffer
    {
        public bool Valid;
        public bool HasPendingEdits { get; private set; } = true;

        public void Configure(PluginBuilder p) => p.Gesture("Pick", "Click");

        public bool ApplyEdits()
        {
            HasPendingEdits = !Valid;
            return Valid;
        }
    }

    [Fact]
    public void PendingFormCanBlockAnActionWithoutLosingItsChanges()
    {
        var registry = new PluginRegistry();
        var form = new PendingForm();
        registry.Activate(new PluginEntry("form", "Form", () => form), temp.FullName);
        Assert.Same(form, registry.Find<IEditBuffer>());
        Assert.Equal(("Pick", "Click"), Assert.Single(registry.Gestures));
        Assert.False(registry.CheckEdits(apply: true));
        Assert.True(form.HasPendingEdits);
        form.Valid = true;
        Assert.False(registry.CheckEdits(apply: false));
        Assert.True(form.HasPendingEdits);
        Assert.True(registry.CheckEdits(apply: true));
        Assert.False(form.HasPendingEdits);
    }

    class Broken : IAtlasPlugin
    {
        public void Configure(PluginBuilder p)
        {
            p.Command("orphan", _ => { });
            throw new Exception("Broken");
        }
    }

    [Fact]
    public void RegistrationIsAtomic()
    {
        var registry = new PluginRegistry();
        var plugin = new PluginEntry("broken", "Broken", () => new Broken());
        registry.Activate(plugin, temp.FullName);
        Assert.Equal("Broken", plugin.Error);
        Assert.Empty(registry.CommandIds);
    }

    [Fact]
    public void RejectInvalidImports()
    {
        var store = new PluginStore(temp.FullName);
        Assert.ThrowsAny<Exception>(() => store.Install(new MemoryStream([1, 2, 3])));
        using var unrelated = File.OpenRead(typeof(Document).Assembly.Location);
        Assert.Throws<InvalidDataException>(() => store.Install(unrelated));
        Assert.Empty(Directory.GetFiles(Path.Combine(temp.FullName, "plugins")));
        foreach (
            var link in new[]
            {
                "--local",
                "file:///tmp/repo",
                "https://user@example.com/repo",
                "http://example.com/repo",
            }
        )
            Assert.Throws<ArgumentException>(() => PluginStore.Repository(link));
        Assert.Equal("example.com", PluginStore.Repository("https://example.com/repo.git").Host);
    }
}
