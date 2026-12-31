using Avalonia.Controls;
using Avalonia.Input;
using Key = AtlasForge.Core.Key;

namespace AtlasForge.Tests;

internal sealed class TestPlugin(Action<PluginBuilder> configure) : IAtlasPlugin
{
    public void Configure(PluginBuilder p) => configure(p);
}

public class ContributionTests
{
    static PluginEntry Add(PluginRegistry registry, string id, Action<PluginBuilder> configure)
    {
        var entry = new PluginEntry(id, id, () => new TestPlugin(configure));
        registry.Activate(entry, Path.GetTempPath());
        return entry;
    }

    [Fact]
    public void BundledToolsAndAssetsBelongToTheirPlugins()
    {
        var registry = new PluginRegistry();
        var entries = BundledPlugins.Create();
        registry.Start(entries, Path.GetTempPath());
        Assert.Equal("editing.select", registry.DefaultTool);
        var editing = new[] { "editing.select", "editing.point", "editing.way", "editing.area" };
        Assert.Equal(editing.Prepend("files.download"), registry.ToolIds);
        Assert.All(editing, id => Assert.Equal("editing", registry.Tool(id)!.Value.Owner.Id));
        Assert.Equal("files", registry.Tool("files.download")!.Value.Owner.Id);
        Assert.IsAssignableFrom<IPendingOperation>(registry.Tool("editing.area")!.Value.Tool);
        Assert.NotNull(registry.GetIcon("files.save")?.Data);
        Assert.NotNull(registry.GetIcon("editing.select")?.Data);
        Assert.IsType<LivePlugin>(registry.GetService<IDataSource>());
        Assert.IsType<LivePlugin>(registry.GetService<ITileSource>());
        Assert.IsType<ImageryPlugin>(registry.GetService<IBackgroundLayer>());
        Assert.IsType<DisplayPlugin>(registry.GetService<IVertexDisplay>());
    }

    [Fact]
    public void MapLabelsDrawAboveHoverAndSelectionHighlights()
    {
        var registry = new PluginRegistry();
        registry.Start(BundledPlugins.Create(), Path.GetTempPath());
        var layers = registry
            .Resolve(p => p.Overlays)
            .ToDictionary(layer => layer.Id, layer => layer.Item.Order);
        var passes = registry.Graphics().Passes;
        Assert.True(passes["line"].Order < passes["vector.relations"].Order);
        Assert.True(layers["editing.selection"] < layers["display.labels"]);
    }

    [Fact]
    public void OverlayAndStyleContributionsUseOrderReplacementAndRollback()
    {
        var registry = new PluginRegistry();
        var calls = new List<string>();
        Add(registry, "first", p =>
        {
            p.Overlay("a", 100, (_, _) => calls.Add("old"));
            p.Overlay("b", 100, (_, _) => calls.Add("b"));
            p.MapStyle("base", 0, (_, s) => s with { Fill = 1, Label = "original" });
            p.MapStyle("other", 10, (_, s) => s with { Fill = 3 });
        });
        Add(registry, "second", p =>
        {
            p.Overlay("a", 50, (_, _) => calls.Add("new"));
            p.Overlay("c", 25, (_, _) => calls.Add("first"));
            p.RemoveOverlay("b");
            p.RemoveMapStyle("other");
            p.MapStyle("label", 100, (_, s) => s with { Label = "custom" });
        });
        var broken = Add(registry, "broken", p =>
        {
            p.RemoveOverlay("a");
            p.RemoveMapStyle("base");
            throw new InvalidOperationException("Rejected");
        });
        Assert.Equal(PluginState.Failed, broken.State);
        registry.ResolveOverlays(null!).Draw(null!);
        Assert.Equal(new[] { "first", "new" }, calls);
        var style = registry.StyleResolver()(null!);
        Assert.Equal(1u, style.Fill);
        Assert.Equal("custom", style.Label);
    }

    [Fact]
    public void OverlayPickingFollowsDrawingOrderAndDefersToLowerLayers()
    {
        var registry = new PluginRegistry();
        var way = new Key(Kind.Way, 7);
        Add(registry, "first", p =>
        {
            p.Overlay("bottom", 10, (_, _) => { }, (_, _) => way);
            p.Overlay("top", 50, (_, _) => { }, (_, _) => Key.N(1));
            p.Overlay("removed", 100, (_, _) => { }, (_, _) => Key.N(2));
        });
        Add(registry, "second", p =>
        {
            p.RemoveOverlay("removed");
            p.Overlay("top", 50, (_, _) => { }, (_, point) => point.X < 10 ? Key.N(3) : null);
            p.Overlay("broken", 80, (_, _) => { }, (_, _) => throw new InvalidOperationException());
        });
        var layers = registry.ResolveOverlays(null!);
        Assert.Equal(Key.N(3), layers.Pick(default, null));
        Assert.Equal(way, layers.Pick(default, Kind.Way));
        Assert.Equal(way, layers.Pick(new(20, 0), null));
        Assert.Null(layers.Pick(new(20, 0), Kind.Node));
    }

    [Fact]
    public void NamedContextsDispatchIndependentlyAndRespectTyping()
    {
        var registry = new PluginRegistry();
        var a = ShortcutScope.Named("probe.left", true);
        var b = ShortcutScope.Named("probe.right");
        int calls = 0;
        Add(registry, "probe", p =>
        {
            p.Command(new Shortcut("probe.action", "Test", "Press", a, [new(Avalonia.Input.Key.F8)]), _ =>
                calls++
            );
        });
        var key = new KeyEventArgs { Key = Avalonia.Input.Key.F8 };
        Assert.False(registry.Shortcut(null!, key, b));
        Assert.True(registry.Shortcut(null!, key, ShortcutScope.Named("probe.left", true)));
        Assert.Equal(1, calls);
        var other = new Shortcut("probe.other", "Test", "Other", b, [new(Avalonia.Input.Key.F8)]);
        var action = Assert.Single(registry.Shortcuts);
        var store = new KeybindStore([action, other]);
        Assert.Null(store.Warning(other, [new(Avalonia.Input.Key.F9)]));
        Assert.NotNull(store.Warning(action, [new(Avalonia.Input.Key.A)]));
        Assert.Null(store.Warning(other, [new(Avalonia.Input.Key.A)]));
    }

    [Fact]
    public void InspectorRulesCanShowContentWithoutASelectedNode()
    {
        var registry = new PluginRegistry();
        bool visible = false;
        Add(registry, "inspector", p =>
        {
            p.Inspector("review", "Review", _ => visible, _ => new Border());
            p.Panel("details", _ => visible, _ => new Border());
        });
        Assert.Empty(registry.Build(UiSlot.Inspector, null!));
        var panel = Assert.Single(registry.Build(UiSlot.Sidebar, null!));
        Assert.False(registry.Visibility(panel.Item)(null!));
        visible = true;
        Assert.True(registry.Visibility(panel.Item)(null!));
        Assert.Equal("Review", Assert.Single(registry.Build(UiSlot.Inspector, null!)).Item.Title);
    }
}
