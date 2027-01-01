[assembly: AtlasForge.AtlasPlugin(
    "fixture",
    "Fixture",
    "1.2.0",
    Author = "Tests",
    Description = "Import fixture"
)]
[assembly: AtlasForge.RequiresPlugin("editing", ">=1.0.0 <2.0.0")]
[assembly: AtlasForge.OptionalPlugin("fixture.optional")]
[assembly: AtlasForge.RequiresApi(">=2.0.0 <3.0.0")]
[assembly: AtlasForge.ProvidesCapability("fixture.service", "1.0.0")]
[assembly: AtlasForge.OptionalCapability("atlas.snapping")]
[assembly: AtlasForge.LoadAfter("editing")]
[assembly: AtlasForge.LoadBefore("fixture.optional")]

namespace AtlasForge.Tests;

public sealed class FixturePlugin : IAtlasPlugin
{
    public void Configure(PluginBuilder p)
    {
        p.Service<Type>(typeof(EditingPlugin));
        p.CliCommand("asset", async (_, token) =>
        {
            using var stream = p.OpenAsset("value.txt") ?? throw new FileNotFoundException();
            using var reader = new StreamReader(stream);
            return int.Parse(await reader.ReadToEndAsync(token));
        });
        p.RemoveCommand("Open");
        p.Command(
            new Shortcut(
                "fixture",
                "Fixture",
                "Run fixture",
                ShortcutScope.Editing,
                [new(Avalonia.Input.Key.F8)]
            ),
            _ => { }
        );
    }
}

public class PluginTests : IDisposable
{
    readonly DirectoryInfo temp = Directory.CreateTempSubdirectory();

    public void Dispose() => temp.Delete(true);

    sealed class WaterOutline : IAreaDrawing
    {
        public IReadOnlyDictionary<string, string> Tags { get; } =
            new Dictionary<string, string> { ["natural"] = "water" };
    }

    [Fact]
    public void AreaFactoryOffersTheEditingDraftWorkflowWithoutBuildings()
    {
        var registry = new PluginRegistry();
        var editing = new EditingPlugin();
        registry.Activate(new PluginEntry("editing", "Editing", () => editing), temp.FullName);
        var factory = Assert.IsAssignableFrom<IAreaToolFactory>(
            registry.GetService<IAreaToolFactory>("editing")
        );
        IAreaDrawing water = new WaterOutline();
        Assert.False(water.KeepActiveAfterDrawing);
        var lake = factory.CreateAreaTool(water);
        var draft = Assert.IsAssignableFrom<IPendingOperation>(lake);
        var doc = new Document();
        editing.Draft.Add(doc.Node(new(10, 10)));
        editing.Draft.Add(doc.Node(new(20, 10)));
        Assert.True(draft.IsPending);
        Assert.False(draft.CanCommit);
        editing.Draft.Add(doc.Node(new(20, 20)));
        Assert.True(draft.CanCommit);
        Assert.Equal(3, draft.PreviewPoints.Count());
    }

    [Fact]
    public void EveryBundledPluginInstallsAndActivatesFromItsOwnAssembly()
    {
        var store = new PluginStore(temp.FullName, includeBundled: false);
        var expected = BundledPlugins.Create().Select(e => e.Id).Order().ToArray();
        Assert.NotEmpty(expected);
        Assert.Equal(BundledPlugins.Names.Length, expected.Length);
        foreach (var path in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Bundled"), "*.dll"))
        {
            using var file = File.OpenRead(path);
            var entry = store.Install(file);
            Assert.False(entry.Enabled);
            Assert.Null(store.Toggle(entry, true));
        }
        var registry = new PluginRegistry();
        var imports = new PluginStore(temp.FullName, includeBundled: false).Entries;
        Assert.Equal(expected, imports.Select(e => e.Id).Order().ToArray());
        registry.Start(imports, temp.FullName);
        Assert.All(imports, e =>
        {
            Assert.Null(e.Error);
            Assert.True(e.Active);
        });
        Assert.Contains(registry.ServiceTypes, t =>
            t.Name == "IPresetSource" && t.Assembly == imports.Single(e => e.Id == "presets").Assembly
        );
        Assert.Contains(registry.ServiceTypes, t => t == typeof(ISnappingService));
        Assert.Equal(4, registry.Graphics().Passes.Count);
    }

    sealed class Extensions(bool fail = false) : IAtlasPlugin, IEditorTool
    {
        public readonly List<DocumentChange> Changes = [];

        public void Configure(PluginBuilder p)
        {
            p.Service<IEditorTool>(this);
            p.Tool("test", this);
            p.OnDocumentChanged((_, change) => Changes.Add(change));
            p.CommandAsync("delay", (_, token) => Task.Delay(Timeout.Infinite, token));
            p.CommandAsync("fault", async (_, _) =>
            {
                await Task.Yield();
                throw new InvalidOperationException("after await");
            });
            if (fail)
                throw new InvalidOperationException("configure failed");
        }

        public void Input(Editor editor, Avalonia.Interactivity.RoutedEventArgs args) => args.Handled = true;
    }

    [Fact]
    public async Task ExtensionsAreAtomicAndAsyncFaultsAndCancellationAreObserved()
    {
        var registry = new PluginRegistry();
        var first = new Extensions();
        var owner = new PluginEntry("first", "First", () => first);
        registry.Activate(owner, temp.FullName);
        registry.Activate(new PluginEntry("bad", "Bad", () => new Extensions(true)), temp.FullName);
        Assert.Same(first, registry.GetService<IEditorTool>());
        Assert.Same(first, registry.Tool("test")!.Value.Tool);
        var change = new DocumentChange(ChangeKind.Merge, 1, [], null);
        registry.Changed(null!, change);
        Assert.Same(change, Assert.Single(first.Changes));
        var old = registry.Lifetime;
        var task = registry.RunAsync("delay", null!, default);
        registry.EndLifetime(true);
        Assert.False(await task);
        Assert.True(old.IsCancellationRequested);
        Assert.False(registry.Lifetime.IsCancellationRequested);
        Assert.Null(owner.Error);
        Assert.False(await registry.RunAsync("fault", null!, default));
        Assert.Equal("after await", owner.Error);
        registry.EndLifetime(false);
        Assert.False(await registry.RunAsync("delay", null!, default));
    }

    [Fact]
    public void ImportedAssemblyRequiresExplicitEnableAndCanOverrideBundledCommands()
    {
        var store = new PluginStore(temp.FullName);
        using var dll = File.OpenRead(typeof(FixturePlugin).Assembly.Location);
        var item = store.Install(dll);
        Assert.False(item.Enabled);
        var first = new PluginRegistry();
        first.Start(new PluginStore(temp.FullName).Entries, temp.FullName);
        Assert.True(first.HasCommand("Open"));
        Assert.False(first.HasCommand("fixture"));
        Assert.Null(store.Toggle(item, true));
        var next = new PluginRegistry();
        var entries = new PluginStore(temp.FullName).Entries;
        next.Start(entries, temp.FullName);
        Assert.All(entries, p => Assert.Null(p.Error));

        Assert.True(next.HasCommand("fixture"));
        Assert.DoesNotContain(next.Shortcuts, s => s.Id == "Open");
        var binding = Assert.Single(next.Shortcuts, s => s.Id == "fixture");
        var path = Path.Combine(temp.FullName, "keybinds.json");
        var shortcuts = new KeybindStore(next.Shortcuts);
        Assert.NotNull(shortcuts.Warning(binding, [new(Avalonia.Input.Key.W)]));
        Assert.Null(shortcuts.Save(path, binding, [new(Avalonia.Input.Key.F9)]));
        var key = new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.F9 };
        Assert.False(next.Shortcut(null!, key, ShortcutScope.Overview));
        Assert.True(next.Shortcut(null!, key, ShortcutScope.Editing));
        Assert.False(
            next.Shortcut(
                null!,
                new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.F8 },
                ShortcutScope.Editing
            )
        );
        var withoutFixture = new KeybindStore(first.Shortcuts);
        Assert.True(withoutFixture.Load(path));
        Assert.Null(withoutFixture.Save(path));
        binding.Set(binding.Defaults);
        Assert.True(shortcuts.Load(path));
        Assert.True(binding.Matches(key));
        Assert.Null(shortcuts.Save(path, binding));
        Assert.False(binding.Modified);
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
    [InlineData("search", UiSlot.HeaderLeft, "search.local")]
    [InlineData("search", UiSlot.HeaderLeft, "search.open")]
    [InlineData("editing", UiSlot.Tools, "Point")]
    [InlineData("editing", UiSlot.Status, "Point")]
    [InlineData("tags", UiSlot.Inspector, "Discard")]
    [InlineData("presets", UiSlot.Settings, "Preset")]
    [InlineData("shortcuts", UiSlot.Settings, "CloseSettings")]
    [InlineData("imagery", UiSlot.ViewMenu, null)]
    [InlineData("display", UiSlot.Settings, null)]
    [InlineData("display", UiSlot.Map, null)]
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
            p.RemoveRenderPass("vector.relations");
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
        Assert.Equal(4, original.Shaders.Count);
        Assert.IsType<RoutePass>(original.Passes["vector.relations"].Create());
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
