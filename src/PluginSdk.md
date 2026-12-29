# AtlasForge plugin SDK 2.0.0

To make an editor plugin, create a .NET 10 class library and reference `AtlasForge.PluginApi` from the SDK feed for your installed app. NuGet will also install `AtlasForge.Core` for map data and `AtlasForge.Rendering` for drawing. All three packages include XML help. Hover over a method in your C# editor to read it.

Use `AtlasForge.Core.Osm` for shared OSM classification, naming, directional tags, relation roles, XML and JSON. Use `editor.Doc.IsArea(feature)` and `editor.Doc.Title(feature)` to include plugin overrides. Register overrides with `GeometryRule`, `FeatureTitle` and `AreaPriority`. Higher area priorities draw above and pick before lower ones.

## Show the selected object's name

Replace the generated class with this file. Pick a unique plugin ID before sharing it.

```csharp
using AtlasForge;

[assembly: RequiresApi(">=2.0.0 <3.0.0")]
[assembly: AtlasPlugin("example.selection", "Selection name", "1.0.0")]

public sealed class SelectionName : IAtlasPlugin
{
    public void Configure(PluginBuilder plugin)
    {
        plugin.Add(plugin.Id + ".name", UiSlot.Inspector, editor =>
        {
            var item = editor.Selected is { } key ? editor.Doc.Find(key) : null;
            return Ui.Note(item == null ? "No selection" : editor.Doc.Title(item));
        });
    }
}
```

1. Run `dotnet build -c Release` in the plugin project.
2. Open **Settings → Plugins → Choose plugin** in AtlasForge. Select your project's DLL from `bin/Release/net10.0`. Leave the SDK DLLs in the build directory.
3. Enable your plugin, click **Done**, then **Restart now**. Only enable code you trust. Plugins run with your account's permissions.
4. Select a node or way in the editor. The inspector now includes the feature's title.

`Configure` registers the control factory. AtlasForge calls the factory again when the selection changes. Return a new control each time. `Selected` is a key, so use `Doc.Find` to read the current object.

## Where to go next

Use `PluginBuilder` to register tools, map layers, generated geometry, menus and docked tabs. Use `Editor.RegisterCommand`, `RegisterControl` or `RegisterOverlay` for temporary contributions after Ready. Dispose their handles on the UI thread. Use `AnalyzeRegionAsync` for cancellable background work.

- Use `PluginBuilder.Tool` to register a tool and `editor.ActivateTool(id)` to enter it. Keep unfinished work on the tool with `IPendingOperation`.
- Use `Inspector` to show a section for specific selections, or `Panel` for a complete sidebar.
- Use `plugin.Dock("example.preview", "Preview", DockSide.Right, e => Ui.Note("Preview"), initiallyFloating: true, floatingSize: new(420, 360), floatingPosition: new(80, 64))` for a floating panel. Size and offset from the editor client area use logical pixels. User placement takes priority.
- Draw with `Overlay` above the map or change colors through `MapStyle`. Style rules run on worker threads.
- Use `PluginBuilder.Command` to register an action. Register a button or shortcut to trigger it.
- Before editing, call `editor.ApplyPendingEdits()` and stop if it returns false. Use `editor.Commit` to update the map and make the change undoable.
- Use `editor.AnalyzeAsync` for expensive calculations. Keep UI code out of the worker callback.
- For tools, service providers, packages and drawing examples, see `PLUGINS.md` in the AtlasForge repository.
