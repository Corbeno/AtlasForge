# Writing AtlasForge plugins

An AtlasForge plugin is a .NET 10 class library. Start with the Home button below. It moves the map and adds a settings page without changing any map data.

| I want to… | Start here |
| --- | --- |
| Build my first plugin | [Create the project](#create-the-project) or [use the packaged SDK](#build-without-a-source-checkout) |
| Add buttons, shortcuts or settings | [Register a plugin](#register-a-plugin) and [remember a setting](#remember-a-setting) |
| Work with the map or pointer | [Find an object on the map](#find-an-object-on-the-map) and [register a tool](#register-a-primary-map-tool) |
| Edit objects and support undo | [Edit a document safely](#edit-a-document-safely) |
| Respond to changes | [Choose a callback](#when-callbacks-run) and [observe individual changes](#observe-individual-changes) |
| Open, save or export data | [Work with files](#work-with-files) |
| Use another plugin | [Declare dependencies](#declare-dependencies) and [look up services](#share-work-between-plugins) |
| Draw custom map graphics | [Build a mesh](#build-a-mesh) or [draw on the GPU](#draw-on-the-gpu) |
| Debug a plugin that fails to load | [Troubleshooting](#share-and-troubleshoot) |

## Create the project

Install the .NET 10 SDK. If you have the AtlasForge source, make a new `CenterMap` folder next to the `AtlasForge` folder. Save the following two files in `CenterMap`. If you have the SDK packages instead, [change the project reference](#build-without-a-source-checkout) before building.

Save this as `CenterMap.csproj`.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../AtlasForge/src/Desktop/AtlasForge.PluginApi.csproj" />
  </ItemGroup>
</Project>
```

Save this as `CenterMap.cs`.

```csharp
using AtlasForge;
using AtlasForge.Core;

[assembly: RequiresApi(">=2.0.0 <3.0.0")]
[assembly: AtlasPlugin("example.center", "CenterMap", "1.0.0",
    Author = "Example Maps", Description = "Center on Des Moines.")]

public sealed class CenterMap : IAtlasPlugin
{
    public void Configure(PluginBuilder plugin)
    {
        plugin.Command("center.go", editor =>
        {
            editor.Camera.Center = Mercator.Project(41.5868, -93.625);
            editor.Camera.Zoom = 17;
            editor.View();
        });
        plugin.Add("center.button", UiSlot.HeaderLeft,
            editor => Ui.Btn("Home", () => editor.Run("center.go"), "home"));
        plugin.Settings("center.page", "Home",
            editor => Ui.Note("Home moves the camera to Des Moines."));
    }
}
```

### How the example works

- `AtlasPlugin` is the manifest. It tells AtlasForge the plugin ID, name and version before any code runs.
- `IAtlasPlugin` marks the class the host creates. Give it a public constructor that takes no arguments. The compiler supplies one here.
- `Configure` describes what the plugin adds. The `PluginBuilder` is for registration. The `Editor` passed to a callback is the live window.
- `Command` gives an action an ID. `Add` tells the editor where to place a control. Pressing Home calls `Run` with the command ID. This lets a button and a shortcut share the same action.
- `Settings` supplies a page. It appears in the settings dialog under Home.

In this guide, examples starting with `plugin.` go **inside Configure**. An example with its own `[assembly: AtlasPlugin(...)]` line describes a separate plugin. Give each its own project and one manifest. Replace `example.` with your own prefix when publishing.

## Try it

1. Run `dotnet build -c Release` in the plugin project.
2. In **Settings → Plugins**, choose **Import file** and select `bin/Release/net10.0/CenterMap.dll`.
3. Enable **CenterMap**, click **Done**, then **Restart now**.
4. Click **Home** in the top bar. The map should move to Des Moines.

Import only `CenterMap.dll`. AtlasForge provides its own SDK libraries. Only enable code you trust. A plugin runs with your account's permissions.

For help in your C# editor, hover over a type or start typing a method call. All three packages include XML help and a [quick start](src/PluginSdk.md). If you reference DLLs directly, keep each matching `.xml` file next to its DLL.

| C# namespace | What you will find there |
| --- | --- |
| `AtlasForge` | Plugin registration, window controls, input, tools and services |
| `AtlasForge.Core` | Map objects, coordinates, files and edits |
| `AtlasForge.Rendering` | Map geometry, image tiles and OpenGL drawing |

The main namespace comes from `AtlasForge.PluginApi.dll`. If both Avalonia and Core define a name you use, qualify it explicitly. For instance, `Avalonia.Input.Key.F8` is a keyboard key and `AtlasForge.Core.Key.N(42)` identifies map node 42.

## Build without a source checkout

The plugin SDK has its own version, currently `2.0.0`. If you already have the three `.nupkg` files, put them together in one folder. If you maintain AtlasForge, you can create that folder by running this command from the repository root in PowerShell or Bash.

```powershell
dotnet build src/Desktop/AtlasForge.PluginApi.csproj -c Release -t:PackSdk "-p:PackageOutputPath=$PWD/bin/sdk"
```

In `CenterMap.csproj`, replace the `ProjectReference` with `<PackageReference Include="AtlasForge.PluginApi" Version="2.0.0" />`. The other two packages are dependencies. To use a local folder alongside your usual NuGet feeds, add the following property inside `PropertyGroup`, adjusting the relative path to your package folder. Then follow [Try it](#try-it).

```xml
<RestoreAdditionalProjectSources>$(MSBuildProjectDirectory)/../AtlasForge/bin/sdk</RestoreAdditionalProjectSources>
```

If you already restored a different local build of the same SDK version, NuGet may reuse it. To try a freshly built SDK in this example, run `dotnet build -c Release -p:RestorePackagesPath=./obj/packages` from the plugin project.

Declare `[assembly: RequiresApi(">=2.0.0 <3.0.0")]` alongside your manifest. The planner checks the range against `PluginHost.ApiVersion` before loading your assembly. An omitted range accepts every SDK. Settings shows incompatible requirements and the installed version.

## Declare dependencies

A standalone plugin like CenterMap can skip this section. Choose a declaration by what your code needs.

- Use `RequiresPlugin` for a specific implementation, for example the catalog types in Presets.
- Use `RequiresCapability` when any compatible implementation can do the job, for example snapping to a node.
- Use `OptionalPlugin` or `OptionalCapability` when your main feature still works without the extra functionality.
- Use `LoadBefore` or `LoadAfter` when you only care about order.

AtlasForge reads the [assembly attributes](src/Desktop/Plugins/PluginManifest.cs) from metadata before executing any code. Every DLL needs one `AtlasPlugin` attribute. Place it after the using directives and before the namespace or entry class. Keep the ID stable when renaming the file or changing the display name. Names and author text come from the plugin and do not verify its publisher.

```csharp
[assembly: AtlasPlugin("example.survey", "Survey tools", "1.2.0",
    Author = "Example Maps", Description = "Review a survey against the map.")]
[assembly: RequiresPlugin("editing", ">=1.0.0 <2.0.0")]
[assembly: OptionalPlugin("presets", ">=1.0.0")]
```

- **IDs** use up to 100 ASCII letters, digits, periods, underscores and hyphens. Start with a letter and avoid a trailing period. IDs and assembly names must be unique even when case is ignored. Use exact casing in declarations.
- **Versions** use three numbers, such as `1.2.0`. Prerelease labels and caret ranges are unsupported.
- **Requirements** can use an exact version or a comparison with `=`, `>=`, `>`, `<=` or `<`. For example, `>=1.0.0 <2.0.0` accepts 1.x releases. Separate comparisons with spaces. Every comparison must pass. Declare each dependency once. Omit the version or use `*` to accept any version.

| Declaration | Behavior |
| --- | --- |
| `RequiresPlugin` | A compatible provider must be enabled and configure successfully first. Missing, disabled, incompatible or failed providers block the consumer and downstream dependents. |
| `OptionalPlugin` | AtlasForge prefers to configure the provider first when available. Your plugin must still work without it. Optional cycles are resolved in stable order. |
| Required cycle | All affected plugins are skipped. Settings shows the chain. Unrelated plugins continue loading. |

**Settings → Plugins** shows pending changes and startup failures beside each plugin. Use the info button for version, services and dependencies. Provider choices appear when multiple implementations are installed or a choice is pinned. Install missing DLLs explicitly. The manager can enable a dependency chain together and asks you to approve every imported DLL in the group. Disabling a provider offers to disable required dependents. Optional consumers remain enabled. Review changes before clicking **Done**. **Later** preserves all running instances until restart. Safe mode excludes imports from dependency resolution.

### Use a plugin's public types

For a dependency on a specific implementation, compile against its actual assembly. For example, add `<ProjectReference Include="../AtlasForge/src/Desktop/Plugins/Bundled/Presets/Presets.csproj" Private="false" />` to access `IPresetSource` with a matching `RequiresPlugin("presets")` declaration. A compiled reference such as `<Reference Include="AdvancedGIS" HintPath="lib/AdvancedGIS.dll" Private="false" />` works too.

Each provider is installed and approved separately. Declare each provider you directly reference, even when another plugin already requires it. The loader supplies its actual assembly. Copying an interface declaration into the consumer creates a different .NET type.

**Required provider.** Call `editor.RequireService<IPresetSource>("presets")` from `Starting` or later. The dependency makes Presets start first. The lookup throws if that plugin did not publish the requested service.

**Optional provider.** Call `editor.HasDependency(plugin.Id, "presets")` before using the provider. This checks the declared range and the active provider. `editor.IsPluginActive(id)` alone does not check the range.

Keep optional types out of your entry class's base types, fields and method signatures. Otherwise .NET can try to load the missing DLL before your check runs. Put those references in a separate class and create it only after the check succeeds. See [TagsPlugin](src/Desktop/Plugins/Bundled/Tags/TagsPlugin.cs) and [PresetFields](src/Desktop/Plugins/Bundled/Tags/PresetFields.cs).

### Replace a provider

Use capabilities for interchangeable implementations. Snapping advertises `[assembly: ProvidesCapability("atlas.snapping", "1.0.0")]` and registers `plugin.Service<ISnappingService>(this)`. A replacement can do the same with a distinct plugin ID and assembly name. The [interface](src/Desktop/Plugins/ISnappingService.cs) is part of `AtlasForge.PluginApi`. If you built a snapping plugin against the previous standalone contract assembly, rebuild it against the updated SDK. Neither the replacement nor a capability consumer needs a reference to Editing.

Declare `[assembly: RequiresCapability("atlas.snapping", ">=1.0.0 <2.0.0")]` or use `OptionalCapability`. Call `editor.GetCapability<ISnappingService>(plugin.Id, "atlas.snapping")` after startup. It returns null if the selected provider is unavailable or failed to publish the contract. Capability versions are independent of plugin versions. Document the expected contract for each capability. For your own shared types, one option is a small independently installed contract plugin referenced by both providers and consumers.

In **Settings → Plugins**, Automatic picks the first enabled compatible provider in discovery order. Choose a provider to pin that capability on the next launch. Only enabled compatible choices are selectable. If a pinned provider is disabled, automatic selection takes over until it is available again or you choose Automatic. Imports always need separate approval. Disabling the automatically selected provider can leave a consumer enabled when another compatible provider is enabled. Changing this setting does not redirect a direct `RequiresPlugin` dependency. A failure during startup is reported without switching to a second implementation mid-session.

### Control ordering

Use `[assembly: LoadBefore("editing")]` or `[assembly: LoadAfter("navigation")]` to order configuration relative to another enabled plugin. These declarations do not enable plugins, import their types or require their presence. Hard ordering cycles block their participants. Other plugins can still start. For pointer and keyboard events use `plugin.Input(HandleInput, priority: 100)`. Higher priorities run first. Equal priorities use reverse plugin order, then registration order within a plugin. Navigation uses −100 so editing and overlays can handle a press first. Mark an event handled to stop dispatch.

## Register a plugin

AtlasForge calls `Configure` once for each editor window. Use the [PluginBuilder](src/Desktop/Plugins/PluginApi.cs) passed to it. Register actions here and use the `editor` argument inside each action to work with the open window.

| Member | How to use it |
| --- | --- |
| `Id` | Your plugin’s identifier. Use it as a prefix, such as `plugin.Id + ".home"`, to keep names unique. |
| `DataDirectory` | Folder for your plugin’s files. Call `Directory.CreateDirectory(plugin.DataDirectory)` before writing. |
| `Add(id, slot, build, order)` | Put a control in the window. The `build` function receives the editor and returns a fresh control. |
| `Settings(id, title, build, order, icon)` | Add a settings page. Supply the page body. AtlasForge adds the heading and scroll bar. |
| `Remove(id)` | Hide a control or settings page. Its command stays available. |
| `Command(id, run, shortcut)` | Name an action and optionally give it a shortcut. The `run` function receives the editor. |
| `Command(shortcut, run)` | Use the shortcut’s ID as the command name. Useful for replacing a built-in action. |
| `RegisterShortcut(shortcut)` | List a [locally handled shortcut](#register-a-keyboard-shortcut) in Settings. |
| `CommandAsync(id, run, shortcut)` | Register an awaitable action with a cancellation token. |
| `Tool(id, tool, isDefault)` | Register a primary map interaction. |
| `Service<T>(provider)` | Publish a window-scoped service. |
| `OnDocumentChanged(run)` | Observe detailed document batches. |
| `RemoveCommand(id)` | Remove an action and its shortcut. Remove its button separately. |
| `FeatureMenu(command, label, available, order, group, icon, section, groupIcon, destructive, promote)` | Show a registered command on right-click. Only the command ID and label are required. |
| `RemoveFeatureMenu(command)` | Hide the entry for a command ID. Its keyboard binding stays active. |
| `On(when, run)` | Call a function each time an editor event occurs. |
| `Gesture(action, gesture)` | Describe a mouse action for the Keybinds page. Use `Input` to implement it. |
| `WrapCommand(id, run)` | Validate, suppress or surround the final command binding. |
| `CliCommand(name, run)` | Run without the desktop using `--plugin`. |
| `OpenAsset(path)` | Open a packaged asset by its path relative to `assets/`. |
| `Input(run, priority)` | Receive editor key presses and map pointer events. Set `args.Handled = true` only when you handle the event. |

IDs are case-sensitive. The example uses `center.button` for the control and `center.go` for its action. You can give several buttons the same action. Use `editor.HasCommand(id)` to check for an action and `editor.Run(id)` to call it. A true result means the command was found. It may still be running.

### Register a keyboard shortcut

Add this inside `Configure` to open the Keybinds page with F8 or Ctrl+F8 while the map has focus.

```csharp
var showKeys = new Shortcut(
    plugin.Id + ".showKeys",
    "My plugin",
    "Show keyboard shortcuts",
    ShortcutScope.Map,
    [new Chord(Avalonia.Input.Key.F8),
     new Chord(Avalonia.Input.Key.F8, Avalonia.Input.KeyModifiers.Control)]);
plugin.Command(showKeys, editor => editor.OpenSettings("keys"));
```

With the Shortcuts plugin enabled, both keys appear under **Settings → Keybinds → My plugin**. Try changing F8 and reopening the editor. The saved choice follows the shortcut ID, so keep that ID stable even if you change the label. Create a new [Shortcut](src/Desktop/Plugins/Shortcut.cs) per window. Give it a unique ID, a section heading, a label, a scope and at least one valid key combination. Duplicate shortcut IDs cause plugin registration to fail.

- `Command` and `CommandAsync` register their shortcuts automatically. Use `Editing` or `Overview` for one map mode, `Map` for both, `TextInput` for editor text fields, or `Editor` for the whole main window. Normal typing stays in text fields. `Settings` applies to the settings window.
- For a control that handles its own key events, call `plugin.RegisterShortcut(binding)` once in `Configure`. In the control’s key handler, check `binding.Matches(e)`, perform the action and set `e.Handled = true`. You control when the handler runs. The scope tells Settings where to check for conflicts. The [preset picker](src/Desktop/Plugins/Bundled/Presets/PresetPicker.cs) uses `ShortcutScope.Named("presets.picker", protectTyping: true)` this way. Use your own prefixed ID for an independent context. For automatic command lookup in a custom window, use `args.Handled = editor.DispatchShortcut(scope, args)` in its key handler.
- Read `editor.Shortcuts` to list active bindings or `editor.GetShortcut("Undo")` to look one up. A missing binding returns `null`. Use `binding.Keys` for the current keys or `binding.Tip` for the label and keys. `editor.CommandButton` follows changes automatically.
- Settings flags overlapping defaults and blocks conflicting edits. When two commands match, the editor checks commands in reverse registration order. Disabling a plugin hides its bindings and keeps its saved choices, even during **Reset all**. With Shortcuts disabled, commands still use their defaults.

### Panels and plugin icons

Use `Inspector` for a section that appears only for certain selections. This example also works for a relation without a map shape.

```csharp
plugin.Inspector("review.members", "Relation",
    e => e.Selected?.Type == AtlasForge.Core.Kind.Relation,
    e => Ui.Note($"Selected relation {e.Selected?.Id}"));
```

The first visible inspector section supplies the heading. Call `RefreshInspector()` when your rules change. This rebuilds controls, so apply pending edits first. Actions alone can show the selection inspector. Use `Panel` for a complete replacement with its own title and controls. The first visible panel by order wins. To open a specific visible panel over another one, pass its control to `editor.RefreshPanels(panel)`. Track your open flag independently because moving the inspector can detach its contents. The editor builds each panel once.

```csharp
bool open = false;
plugin.Panel("review.panel", e => open, e => Ui.Btn("Close", () =>
{
    open = false;
    e.RefreshPanels();
}));
plugin.Command("review.open", e =>
{
    if (!e.ApplyPendingEdits()) return;
    open = true;
    e.RefreshPanels();
});
```

Use `plugin.Icon` to load a single-path SVG sized for the standard icon canvas. For an embedded resource with logical name `Review.flag.svg`, use the following code inside `Configure`.

```csharp
var flag = plugin.Icon("review.flag", GetType().Assembly, "Review.flag.svg");
plugin.Settings("review.options", "Review", e => Ui.Note("Review options"), icon: flag);
```

The returned handle also works with `Ui.Icon`, `Ui.Btn` and `editor.CommandButton`. You can pass a readable stream instead of an assembly and resource name. Dispose the stream after registration. Other plugins can use `editor.GetIcon("review.flag")` and fall back to a shared icon if it returns null.

Use `UiSlot.StatusLeft` for bottom-left controls such as `validation.review` and `search.stop`. Search shows the latter while **Keep searching** watches new document merges. Right-aligned indicators use `UiSlot.Status`. Their defaults in display order are `editing.selected`, `vector.count`, `vector.gpu`, `live.progress`, `navigation.coordinates`, `navigation.zoom` and `changes.review`. Replace or remove them by ID. Use `EditorEvent.Tick` for inexpensive updates.

### Feature menu

The Editing plugin calls `editor.OpenFeatureMenu(key)` without opening the inspector. Availability callbacks and map overlays see the targeted feature in `Selection` and `Selected`. The temporary selection lasts while the menu is open and does not fire `SelectionChanged`. Choosing a command selects that feature before the command runs. Dismissing the menu leaves the original selection intact. Right-clicking a member of a group or calling `editor.OpenFeatureMenu()` targets the current selection. Menu entries use the current command and its active map shortcuts, including any alternates. Missing commands are skipped. Entries with the same command ID replace earlier ones. Lower orders appear first, with 100 as the default.

Use a shared `group` for a submenu or a path like `Transform/Nudge` for nested menus. Empty groups stay hidden. Set `groupIcon` on the outer group. A change in `section` between adjacent actions adds a separator. Set `destructive: true` to highlight a command icon. A `promote` callback can return a top-level order for the current target or null to keep the usual group and order. Both `FeatureMenu` and `ContextMenu` accept an optional `icon` for the command. Pass a shared name such as `icon: "copy"` or a `UiIcon` returned by `plugin.Icon`.

For example, add this to `Configure` to offer an action only for a single node.

```csharp
var center = new Shortcut(plugin.Id + ".center", "Map", "Center node",
    ShortcutScope.Editing, [new Chord(Avalonia.Input.Key.F8)]);
plugin.Command(center, editor =>
{
    if (editor.Selected is { Type: AtlasForge.Core.Kind.Node } key
        && editor.Doc.Find(key) is { } node)
    {
        editor.Camera.Center = node.Position;
        editor.View();
    }
});
plugin.FeatureMenu(center.Id, "Center node",
    e => e.Selection.Count == 1 && e.Selected?.Type == AtlasForge.Core.Kind.Node,
    order: 70, group: "Select");
```

Availability callbacks run on every menu opening. Keep them quick and free of side effects. Check preconditions inside the command too, since keyboard activation bypasses the menu. See [EditingKeys.cs](src/Desktop/Plugins/Bundled/Editing/EditingKeys.cs) for IDs and default shortcuts. Use `editing.insert` for the pointer-based Insert vertex command.

| Commands | Selection and behavior |
| --- | --- |
| `editing.join`, `editing.project` | Select nodes and optionally one way. Join bends the way through each node. Project moves each node onto the way. Without an explicit target each node uses the nearest eligible edge within picking distance. |
| `editing.detach` | Keep the node and remove it from its way. For a shared node also select the way to change. |
| `editing.intersections` | Select ways and confirm that all crossings meet at the same level. Existing junction vertices are reused. |
| `editing.deleteSegment`, `editing.splitHere`, `editing.splitMode` | Right-click an edge to delete or split it. Split mode waits for a click on the selected open line. |
| `editing.accuracy` | Click to move the nearest vertex. Ctrl-click inserts and Alt-click removes. Each click has its own undo step. Escape exits. |
| `editing.simplify` | Adjust tolerance in meters with the minus and plus buttons. Review the outline and confirm. Tagged and shared nodes stay in place. |
| `editing.extrude`, `editing.parallel` | Start on an edge, move the pointer and click to apply. Shift adds two corners when extruding. Parallel creates an independent untagged way. |
| `editing.angles` | Toggle 45-degree snapping relative to the previous segment in standard drawing. Hold Alt or Shift to bypass. The `editing.drawing` menu also offers this command while drawing. |
| `editing.arc`, `editing.distribute` | For an arc select a three-vertex open way or three nodes in start, middle, end order. Distribute spaces nodes evenly on a straight line between endpoints. |
| `editing.duplicate` | Ctrl+Shift+D creates an offset copy without changing the geometry clipboard. |
| `tags.copy`, `tags.paste` | The Tags plugin uses the system clipboard and `TagText` format. Paste merges keys across the selection and asks before overwriting conflicting values. |
| `editing.replaceGeometry` (Ctrl+Alt+G) | Select an original way, then an independent replacement of the same open or closed kind. The first way retains its ID and compatible memberships. Conflicting tags or lost shared or tagged nodes block replacement. |
| `editing.replaceMembership` (Ctrl+Alt+R) | Select a member, then its replacement of the same kind. Retain both features and update the roles in all supported loaded parents. |
| `editing.splitObject` (Ctrl+Alt+X) | Select two nonadjacent vertices on an area. Optionally include its outline or multipolygon. A single closed outer with closed holes can split into two multipolygons if the cut avoids the holes. |
| `editing.updateMultipolygon` (Ctrl+Alt+B) | Select a multipolygon or a member, optionally with additional outlines. Recompute roles for closed rings and move compatible area tags from closed outer ways. |
| `editing.subtractArea` (Ctrl+Alt+D), `editing.intersectArea` (Ctrl+Alt+I) | Select the target area first and the mask second. The second way stays intact. Holes and disconnected results use a multipolygon. |

The feature menu groups membership replacement and multipolygon updates under **Relations** and the other advanced edits under **Geometry**. Each accepted edit includes all changed members and parents in one undo step. Split at vertices, Split here, Split mode and Combine also handle compatible route, boundary, multipolygon and turn restriction memberships. Load complete members first. A partial route merge or an ambiguous turn requires manual review.

### Where controls appear

Use a [Ui](src/Desktop/UI/Design.cs) helper or return an Avalonia control. Each control can have only one parent. Smaller `order` values come first. The default is 100. For `icon`, use a [bundled icon](assets/icons) name without the file extension, such as `home`.

| UiSlot | Location |
| --- | --- |
| `HeaderLeft` | Next to the logo and File menu |
| `HeaderRight` | Near View and Settings |
| `OverviewTools` | Toolbar shown only in overview mode |
| `Tools` | Tool strip above the map, hidden in overview mode |
| `Map` | On top of the map. Set alignment and margins to position it. |
| `ViewMenu` | A section in the View menu |
| `Inspector` | Details for the selected feature. The editor rebuilds this control when selection changes. |
| `InspectorActions` | Footer controls dock left by default. Use `DockPanel.SetDock(control, Dock.Right)` to dock right. Earlier controls get space first. Read the selection when clicked. |
| `Attribution` | Below the OpenStreetMap credit |
| `Status` | Right side of the bottom bar |
| `StatusLeft` | Left side of the bottom bar |
| `Settings` | A settings page. Use `plugin.Settings(...)` for this slot. |

For example, put this inside `Configure` to show the selected feature’s name in the inspector.

```csharp
plugin.Add("center.name", UiSlot.Inspector, editor =>
{
    var feature = editor.Selected is { } key ? editor.Doc.Find(key) : null;
    return Ui.Note(feature == null ? "No feature selected" : editor.Doc.Title(feature));
});
```

Use `Ui.Toggle(title, value, update)` for a checkbox. The callback receives the new value. Your plugin decides how to save it. For a group of choices, `ViewChoices<T>` shows a flat list and adds a filter above six options. Supply each choice as `(Id, Title, Keywords, Favorite)`. Use `true` for a starred row, `false` for an unstarred row and `null` to omit the star. Starred rows appear first. Read `Selected` and handle `Changed` for selection. Handle `FavoriteChanged` separately to save the ID and star state. See [ImageryPlugin](src/Desktop/Plugins/Bundled/Imagery/ImageryPlugin.cs) for a complete example.

Use `editor.CommandButton(title, icon, shortcut)` to make a button that runs the current action for a shortcut ID. Its tooltip follows the shortcut. Call `editor.OpenSettings(pageId)` to show a specific page. The ID is the first argument to `plugin.Settings`.

### Remember a setting

Add this inside CenterMap’s `Configure`. It adds a checkbox to the View menu. Change the option, restart the editor and open View again to check that the value was saved.

```csharp
var option = plugin.Id + ".showHints";
plugin.Add(plugin.Id + ".hints", UiSlot.ViewMenu, editor =>
    Ui.Toggle("Show hints", editor.Preferences.Get(option, true),
        enabled => editor.SetPreference(option, enabled)));
```

The second argument to `Get` is the default for a missing or unreadable value. Read and write the same type. `SetPreference` displays file errors. Use `editor.Preferences.Set` if you want to handle the returned error message yourself. The preference keys are shared across plugins, so include your ID. Display and Editing already use `Labels`, `Nodes` and `Snap`.

Use `plugin.DataDirectory` for private files. Create the directory before writing. `PreferenceFile.Write(fullPath, bytes)` replaces a small file and returns null on success. Packaged assets are read-only. Open them with `plugin.OpenAsset` and dispose the stream after use.

### When callbacks run

For a normal window the host calls `Configure`, then `Starting` and any [asynchronous setup](#initialize-and-shut-down), then builds controls. `Ready` means the layout is available. Wait for `Opened` if you need the initial camera position. An event handler registered with `plugin.On` runs on the UI thread and cannot be awaited by the host. Use `CommandAsync` for a user action that needs to wait.

| EditorEvent | What you can do |
| --- | --- |
| `Starting` | Set up the map before AtlasForge builds the layout. |
| `Ready` | Change the finished window layout or inspect `SettingsContent`. |
| `Opening` | Set the initial camera center and zoom. |
| `RememberView` | Schedule a save for a view the user wants to keep. |
| `Restarting` | Flush pending state before the next process starts. |
| `Tick` | Refresh counters while the editor is open. |
| `Opened` | Use the initial camera position. Map data may still be loading. |
| `ViewChanged` | Reposition an overlay after a pan, zoom or resize. Keep this fast. |
| `DocumentReplaced` | Drop references to the old document. The editor has cleared the selection. |
| `DocumentSaved` | Refresh after a successful full save changes the comparison baseline. |
| `DocumentChanged` | Read updated data after edits, undo, redo or downloads. |
| `SelectionChanged` | Read `Selected`, which can be null. |
| `SourceChanged` | Refresh provider-specific controls. |
| `ContributionsChanged` | A temporary command, control or overlay changed. |
| `ToolChanged` | Read `ActiveTool` for the ID and `CurrentTool` for the instance. |
| `PointerCaptureLost` | Clear any drag in progress, even if the pointer left the window. |
| `InspectorClearing` | Release references to controls that are about to leave the inspector. |
| `OverviewChanged` | Check `Camera.Overview` to switch between overview and editing controls. |
| `Closed` | Stop timers, cancel work and detach handlers. Also runs during cleanup after failed startup. |

## Extend a running window

### Add temporary controls and commands

Keep the builder passed to `Configure` as the identity of your plugin. After `Ready`, pass it to an editor registration method on the UI thread. For example, a preview mode could hold these handles until the user closes the preview.

```csharp
var command = editor.RegisterCommand(plugin, plugin.Id + ".clear",
    (window, token) =>
    {
        window.Select(null);
        return System.Threading.Tasks.Task.CompletedTask;
    });
var button = editor.RegisterControl(plugin, UiSlot.Tools,
    Ui.Btn("Clear", () => editor.Run(plugin.Id + ".clear")));
```

Call `button.Dispose()` and `command.Dispose()` on exit. The editor also disposes registrations when the window closes. Use unique IDs. A temporary command accepts an optional shortcut. `RegisterOverlay(plugin, id, order, draw)` uses the same order as permanent overlays. `RegisterControl` appends to a header, toolbar, map, inspector action strip, attribution or status slot. Keep settings pages, tools, services, GPU passes and other startup contributions in `Configure`.

### Add a context menu or docked tab

```csharp
plugin.Command("example.clear", e => e.Select(null));
plugin.ContextMenu("map", "example.clear", "Clear selection",
    e => e.Selected != null);
plugin.Dock("example.results", "Results", DockSide.Bottom,
    e => Ui.Note("Results appear here"));
```

The editor opens `map` on an unhandled right click with no drag or feature menu. Use `feature` to extend the selection menu or call `editor.OpenContextMenu("example.menu")` from your own input handler. Commands see the original pointer position in `editor.Mouse`. Availability runs when the menu opens. Recheck the target before editing. `RemoveContextMenu(menu, command)` removes one entry.

Use `Dock` for an independent panel. Give it a stable, plugin-prefixed ID and return a fresh, unattached control. The host builds it once per editor. Dragging a tab away from its tab bar moves its control into an owned window with a draggable header and resize edges. Dropping on a highlighted editor edge docks the same control. Hold Ctrl to keep it floating or press Esc to cancel. Tabs can share a floating window. Dropping on the left or right half of a tab inserts before or after it in a docked or floating group. Dropping on the body of a floating window appends the tab. On a left or right edge, the two halves of the panel body insert a new group above or below it. Panels registered on the same edge still share tabs by default. AtlasForge restores open and hidden panels, the active tab in each group, tab order, group membership, vertical proportions, edge sizes and floating window bounds. Panels start docked on the registered side unless configured to float.

To start in a separate window, set `initiallyFloating`. The edge remains the fallback when the window closes.

```csharp
plugin.Dock("example.preview", "Preview", DockSide.Right,
    editor => Ui.Note("Preview"),
    initiallyFloating: true,
    floatingSize: new(420, 360),
    floatingPosition: new(80, 64),
    close: editor => editor.SetDockVisible("example.preview", false));
```

Supply `close` to show an × in the top-right corner of the active group or floating window. The plugin decides how to close, including whether to validate pending edits or hide the panel. Omit it to leave the header without a close action.

The size and position are optional, in logical pixels. The position is relative to the top-left corner of the editor’s client area. A floating panel defaults to 410 × 560 at (48, 80). AtlasForge fits it to the monitor’s working area with a minimum size of 330 × 280. A docked panel can also set these options for **Pop out** in its right-click menu. Dragging uses the pointer position. Saved user placement overrides plugin defaults until you right-click a panel tab and choose **Reset panel layout**. Combine `initiallyVisible: false` with `initiallyFloating: true` to float on first use.

Pass `initiallyVisible: false` to hide an optional panel on first use. A restored panel can appear without a toggle command, so initialize its content when building it or when it joins the visual tree. Call `editor.SetDockVisible(id, true)` to show and select it or pass false to hide it while retaining its controls. Use `editor.IsDockActive(id)` to check whether a tab is selected in its docked or floating group before toggling it. Switching tabs and moving between windows can temporarily detach controls. Resolve dialog owners from `TopLevel.GetTopLevel(control)` when showing a dialog. Call `editor.MoveDock(id, DockSide.Right)` to dock, select and remember a tab. Use `RemoveDock(id)` to suppress an earlier registration. After layout, `editor.MapViewport` gives the visible map rectangle in surface coordinates.

The selection inspector (`atlas.inspector`) hosts `Inspector`, `InspectorActions` and full `Panel` replacements together. Changes (`changes.panel`) and Validation (`validation.panel`) are independent docks.

### Add validation rules

The optional Validation panel plugin (`validation.panel`) owns the bottom-left button (`validation.review`), left dock (`validation.panel`), commands `validation.toggle` and `validation.scan`, background scans and incremental issue list. A plugin can supply checks independently of the bundled Validation plugin. Register in `Configure` and use a unique rule ID.

```csharp
plugin.ValidationRule("example.bench-material", (doc, feature) =>
    feature.Get("amenity") == "bench" && feature.Get("material") == ""
        ? [new OsmIssue(feature.Key, "Bench materials", "Check the bench material.", false)]
        : []);
```

Return findings for the checked object. Use a consistent category and severity for each check. Set `Error` to true for invalid data. The editor groups findings by category and ignores duplicate messages for the same object and severity. An edit rechecks changed objects, members and parents. Set `OsmIssue.Related` to the keys of a group that should be selected and rechecked together, including the primary key.

Treat the document and features as read-only. Edit checks run on the UI thread and must be fast. Full scans run on a worker with a separate indexed document. For settings or batch-local caches, use `plugin.ValidationRule(id, editor => doc => new ValidationBatch(check))`. Capture immutable settings in the outer function on the UI thread. Build caches in the inner function for that document revision. Use `IncludeAffected` to include additional keys such as nearby ways. Call its callback with each extra key. Use `Watch` for objects that may need rechecking on later downloads even when they have no findings.

A later registration with the same ID replaces the earlier one. Use `plugin.RemoveValidationRule("validation.osm")` after the bundled provider to suppress its checks, or disable **OSM validation rules** in Settings. Disable **Validation panel** separately to remove its UI and background work. A different presenter can check `editor.HasValidationRules` after initialization and call `editor.CaptureValidationRules()` on the UI thread. Invoke each factory on the document thread, skip batches marked `Failed` and call `batch.Fail(error)` if a rule throws. This reports the exception to the provider.

### Customize names and areas

```csharp
plugin.FeatureTitle("example.ref", 100, f =>
    f.Get("ref") is { Length: > 0 } code ? code : null);
plugin.GeometryRule("example.track", 100, f =>
    f.Get("sport") == "running" ? false : null);
plugin.AreaPriority("example.parks", 50, f =>
    f.Get("leisure") == "park" ? 200 : null);
```

The [shared OSM helpers](src/Core/Osm) work without an editor or plugins. Call `Osm.IsArea(feature)` for the default classification, `Osm.IsBuilding(feature)` to recognize buildings and building parts, and `Osm.Describe(feature)` for the default display name.

Use `doc.Title(feature)`, `doc.IsArea(feature)` and `doc.Geometry(feature)` to include plugin overrides. Higher rule orders run first. Return null to try the next rule. If every rule defers, the document uses the shared OSM defaults. Only closed ways can become areas. The title fallback respects the document’s area classification.

The integer returned by `AreaPriority` controls drawing and picking. Higher values draw later and win overlapping area hits. Unmatched areas use 0. VectorMap registers `vector.buildings` at order 0 and returns 100 for building footprints and parts. The example places parks above buildings. Use a few shared levels to keep draw calls low. Keep rules fast and free of side effects. The index captures `Shape.IsArea` and `Shape.AreaPriority` for both picking and mesh workers. For a standalone document, install callbacks with `doc.SetFeatureRules(area, title, areaPriority)`.

### Index relation geometry

Register a `RelationGeometry` rule to map a relation to a `Shape` or `MultipartShape`. The following rule uses the first way with role `outline` as a site footprint.

```csharp
plugin.RelationGeometry("example.site", 10, (doc, relation) =>
{
    if (relation.Get("type") != "site") return null;
    foreach (var member in relation.Members)
        if (member.Role == "outline" &&
            doc.Index.Shapes.TryGetValue(member.Ref, out var way) && way.Data.Closed)
            return new Shape(relation, way.Points, way.Box) { IsArea = true };
    return null;
});
```

Higher orders run first. Return null to defer. Geometry rules run on the UI thread when rules bind or when a relation, member way or member node changes. Read the document here and return immutable geometry. Use `AreaPriority` and `MapStyle` for ordering and paint. For headless use, pass a relation callback as the fourth argument to `doc.SetFeatureRules`.

`Index.RelationShapes` exposes derived geometry. It shares cell snapshots, invalidation and picking with `Index.Shapes`. Use `waysOnly: true` to target a member way. `Shapes`, `Intersecting` and `Enclosed` still expose the original nodes and ways for editing. Custom mesh layers receive relation shapes too. Check `Data.Key.Type` when a layer needs only ways.

### Shared OSM helpers

`Feature.Revision` carries the published OSM user, timestamp, changeset and visibility when available. Local edits keep this metadata. Full XML saves preserve it and change exports omit it. `Osm.ReadJson` preserves repeated keys in history responses. Compare versions before merging them into a document. The Live plugin contributes the history button in `InspectorActions`.

These helpers ship in `AtlasForge.Core` and work in headless commands and worker code. They do not access the active editor or change the current document.

| Task | API |
| --- | --- |
| Interpret tags | `Osm.Highway(feature)` returns the highway class and a link flag. `Osm.IsWater`, `Osm.IsWoodland` (natural wood or forest), `Osm.IsVegetated` and `Osm.IsSharedPath` check common tag combinations. |
| Classify geometry | `Osm.Geometry(feature, vertex, area)` accepts parent and area information. Use `doc.Geometry(feature)` when you have a document. |
| Reverse direction | `Osm.Reversed(feature, preserveTravel: true)` returns a copy with reversed node order and directional tags. Use false to leave the explicit one-way tag unchanged. |
| Work with tags | `Osm.MergeTags(features)` reports all conflicting keys and their distinct values in one exception. `Osm.MaxTagLength` limits each key and value. `TagText.Parse` and `TagText.Format` handle escaped drafts. |
| Expand a selection | `Osm.Parts(doc, selection)` walks nested relations and yields loaded nodes and ways once per key. Use `Feature.Members` directly for ordered occurrences and roles. |
| Assemble boundaries | `Osm.RelationRings(doc, relation)` joins way fragments by endpoint ID and returns closed projected rings for even-odd filling. An empty result means no complete, consistent polygon was found. |
| Preview partial boundaries | `Osm.LoadedRelationGeometry(doc, relation, positions)` returns closed rings, an `Inverted` flag and open paths split at missing nodes. Optionally pass projected positions keyed by node ID to preview edits. Open paths run with the estimated area to their right in screen coordinates. Winding and member roles determine this preview. Straight fragments use member direction for outer ways and its reverse for inner ways. For an incomplete multipolygon with only holes at the outermost loaded level, use the exterior of the even-odd fill. Keep using `RelationRings` for validation and edits. |
| Assign relation roles | `Osm.MultipolygonRoles(rings)` returns inner and outer roles in input order for closed rings without overlaps or shared edges. Isolated point contacts are allowed. |
| Rewrite way memberships | `Osm.SplitWayMembers(items, relation, original, pieces)` takes pieces in the original direction and a lookup of current members and nodes. `Osm.CombineWayMembers(relation, ways, joined)` takes the original ways in their order along the result. Both return a revised relation for the caller to validate and commit. |
| Check turn restrictions | `Osm.RestrictionConnected(relation, items)` checks endpoint connectivity through a via node or ordered via ways. Pass the proposed member lookup before committing. |
| Read map data | `Osm.ReadJson(stream)` reads an OSM elements response. `Osm.Read(stream)` reads XML. `Osm.FormatBounds(rect)` converts a projected rectangle to an API bounding box. |

### Combine providers and layers

Use `plugin.Layer("example.weather", "Weather", source, order: 20, attribution: "Weather team")` with an `IMapLayer`. Implement `ViewChanged` to request data, `Draw` to paint cached graphics, or both. Respect local mode, cancel old requests on `Reset` and release resources on `Closed`. Reset can run several times. Layers draw in ascending order above base tiles and below overlays. View lists each layer with visibility and opacity controls. From `Ready`, use `editor.Layers` to change those values. Hiding a layer resets it. `RemoveLayer(id)` suppresses an earlier registration.

The primary editable and overview providers default to the last registration of each kind. When several exist, use View or call `SelectDataSource(pluginId)` and `SelectTileSource(pluginId)`. The previous provider receives `Reset` or `ITileSource.Deactivate`. Switching is per window and preserves local mode. Resolve the final startup providers at `Ready` because a later provider can fail during initialization. Read `editor.DataSource` and `editor.TileSource` again on `SourceChanged`. Each provider operation has its own failure count so a suspended drawing or view callback does not suppress cleanup.

### Add generated vector geometry

```csharp
plugin.MeshLayer("example.crossbars", new AtlasForge.Rendering.MeshLayer(
    250, (cell, shapes) => shapes
        .Where(s => s.Points.Length > 1)
        .Select(s => new AtlasForge.Rendering.MapLine(
            s.Points[0], s.Points[1], 3, 0xff9933)),
    MinZoom: 17));
```

Add `using System.Linq;` for the query. VectorMap calls the generator concurrently for populated cells. Return world coordinates and RGB colors. Standard stroke orders are 0 for outlines, 100 for casing, 200 for roads, 300 for arterial roads, 400 for vertices and 500 for tagged points. Zoom limits are inclusive. These orders apply within the stroke pass. `RemoveMeshLayer(id)` suppresses a generator. A custom mesh builder can capture `editor.MeshLayers` on Ready and pass them as the fourth argument to `Mesh.Build`. Extra ranges follow the standard ranges in `Mesh.Starts`.

### Handle repeated failures

The editor records callback failures in `editor.PluginFaults`. After three failures in a session it skips that callback. Other callbacks can continue. A suspended command wrapper blocks its command until retry. Inspect **Settings → Plugins** and choose **Retry callbacks** or call `editor.RetryPlugin(pluginId)` to clear the counters and refresh the map. This covers commands, middleware, input, editor events, change listeners, map source updates, layers, overlays, rules and geometry generators. Handle exceptions in your own tasks and Avalonia handlers. A failed edit buffer blocks edits until it succeeds. A pass that fails to initialize or draw pauses immediately. Retry releases its resources and creates a fresh pass on the next frame. Startup and shader compilation errors use separate recovery paths.

## Work with the editor

Use the [Editor](src/Desktop/UI/Editor.cs) passed to your callback. It is an Avalonia window. Keep UI changes on the UI thread.

| Member | Meaning |
| --- | --- |
| `Doc` | Current map data and edit history. Read it again after a document change. |
| `Selected` | Last selected feature key, or null. Call `Select(key)` to select one or `Select(null)` to clear it. |
| `Selection` | All highlighted keys in selection order. Call `SelectMany(keys)` to replace them. Selected is the last key. Tags uses the whole selection for group edits. |
| `ActiveTool` | Current tool ID. Call `ActivateTool(id)` to switch and `FinishTool()` to return to the default. |
| `PendingOperation` | Current unfinished tool operation, or null. |
| `Hover` | Shape under the pointer or snap target, if any. |
| `Mouse` | Pointer position on the map surface. Convert it with `editor.Camera.World(editor.Mouse)`. |
| `Camera` | Map center, size and zoom. Call `View()` after moving it. Use `View(false)` for a temporary view. |
| `Map` | Map renderer. A custom `BuildMesh` function runs on multiple worker threads. Keep UI work out of it. |
| `SidePanel` | Read the current full panel. Call `RefreshPanels()` when visibility changes. |
| `Surface` | Overlay that receives pointer events. Use `args.GetPosition(editor.Surface)` for a pointer event. |
| `TileSource` | Active overview tile provider, or null. |
| `DataSource` | Active provider of editable data. Check `Online` for editable map requests. |
| `PressPosition` | Where the current press began on the map. Subtract this from `Mouse` to measure a drag. |
| `HasDragged` | True after the pointer travels beyond the editor’s click threshold. |
| `ViewButton` | Button that opens the View menu. A layer can highlight it when active. |
| `DocumentName` | Name shown in the title bar. |
| `Gestures` | Action names and mouse gestures supplied by active plugins. |
| `HasPendingEdits` | True when a plugin has unsaved input outside the document. |
| `IsLocal` | Whether the editor treats the current map as local data. |
| `IsBusy` | A file operation is running. Wait before editing. |
| `Unsaved` | Edits, pending tags or an unfinished drawing need attention before you replace the document. |
| `Commands` | IDs of the actions registered in this window. |
| `SettingsContent` | Shared settings panel. Call `OpenSettings()` to show it. |

### Find an object on the map

A **node** is one location. A **way** is an ordered list of node IDs, such as the outline of a building. A **relation** groups objects by role. VectorMap registers `vector.areas` through `RelationGeometry` to index multipolygons and boundaries. Cell workers resolve their styles, tessellate closed rings with even-odd parity and prepare upload data alongside ways. The `fill` pass draws area ribbons below roads and nodes. The `vector.relations` GPU pass at order 350 draws routes above roads and nodes. Use `RemoveRenderPass("vector.relations")` to hide them. Use `doc.Index.Pick` with `areaInset: (style?.Inset(camera.Zoom) ?? 0) / camera.Scale` for both ways and relations. Editing highlights the same band on hover and selection. VectorMap selects [repeating area patterns](#add-a-ribbon-pattern) through `vector.default`. Boundaries and `area=no` relations stay outline-only. In `vector.default`, bare multipolygon ways inherit the parent outline style, even when only some members are loaded. Clicking a complete boundary selects its relation. Alt-click targets the member way. A relation can be selected without a shape. Relations contributes `relations.members` and `relations.parents` to the inspector, `relations.browse` to the map context menu and `relations.membership` to the feature menu. Tags edits relation tags.

A **key** combines kind and ID. A **feature** contains the data for that key. A **shape** adds the points and bounds used for drawing. A way can exist in `Doc` without a shape if some nodes are missing.

| Starting value | Conversion | Result |
| --- | --- | --- |
| Latitude and longitude in degrees | `Mercator.Project(lat, lon)` | Projected world position |
| Pointer on the map | `editor.Camera.World(editor.Mouse)` | Projected world position |
| Node position | `editor.Camera.Screen(node.Position)` | Logical pixels relative to `editor.Surface` |
| Projected world position `p` | `Mercator.Lat(p.Y)` and `Mercator.Lon(p.X)` | Latitude and longitude in degrees |
| Distance in logical pixels | Divide by `editor.Camera.Scale` | Distance in world units |

For example, add this command and shortcut inside `Configure`. Point at a node or line in editing mode and press F9.

```csharp
var pick = new Shortcut(plugin.Id + ".pick", "Map", "Select at pointer",
    ShortcutScope.Editing, [new Chord(Avalonia.Input.Key.F9)]);
plugin.Command(pick, editor =>
{
    if (editor.IsBusy || !editor.ApplyPendingEdits()) return;
    var camera = editor.Camera;
    var world = camera.World(editor.Mouse);
    var hit = editor.Doc.Index.Pick(world, 6 / camera.Scale);
    if (hit != null) editor.Select(hit.Data.Key);
});
```

`Pick` tests nodes and way segments, with nodes taking priority. Its radius is capped at ten world units. Use `nodesOnly: true` or `waysOnly: true` to limit the search. Use `Index.Intersecting(bounds)` to get each shape whose bounding box touches or overlaps a world rectangle once. Check its segments for exact distances. For a rectangular selection, `Index.Enclosed` returns features whose entire bounds fit inside a world rectangle. To respect the user's snapping preferences, use the [snapping service](#register-a-primary-map-tool) instead.

To move the camera, set `Center` and `Zoom` or call `ZoomAt(editor.Mouse, 1)`. Finish with `editor.View()`. A zoom increase of one doubles the scale. `View(false)` skips remembering the new location.

## Edit a document safely

Before editing, check `editor.IsBusy` and call `editor.ApplyPendingEdits()`. Stop if it returns false. A form may still be holding invalid input. Fetch the current feature with `editor.Doc.Find(key)` after that check. It returns null if the object is gone.

| Goal | Method |
| --- | --- |
| Create a node | `doc.Node(worldPosition)` prepares a feature with a new negative ID. Commit it to insert it. |
| Create a way | `doc.Way(ids, area)` takes node IDs in order. Repeat the first ID at the end to close the outline. Setting `area` adds the area tag. |
| Change tags | Copy `feature.Tags` into a dictionary, edit it and assign it in a `with` expression. `feature.Get("name")` returns an empty string for a missing tag. |
| Validate pasted tags | `TagText.Parse(text, out var tags)` returns null on success or the first error message. Only use the result on success. `TagText.Format(tags)` converts back to text. |
| Delete an object | Stage `batch.Delete(feature)` and update or delete all parents that refer to it. `doc.Users(feature.Key)` only knows about loaded parents. |
| Undo or redo | In the editor, use `editor.Run("Undo")` or `editor.Run("Redo")` when registered. For a standalone document use `doc.History(false)` to undo or `doc.History(true)` to redo. If a newly loaded parent still references an object the step would remove, either call throws `InvalidOperationException` and leaves the document and both stacks unchanged. |
| Restore saved objects | `doc.Revert(keys, plugin.Id)` records a new undo step. It can also restore missing members. Refresh the editor afterward. |

To match area hover and selection, declare `OptionalCapability("atlas.area-style", ">=1.0.0 <2.0.0")` and capture `var inset = editor.BindCapability<IAreaStyle, double, double>(pluginId, "atlas.area-style", "Inset", (style, zoom) => style.Inset(zoom), 0);` at Ready. VectorMap supplies this capability. Use `editor.Doc.Index.Pick(world, radius, areaInset: inset(editor.Camera.Zoom) / editor.Camera.Scale)`. This includes points inside an area within the given world distance of its boundary. Pass `double.PositiveInfinity` for the whole interior. With area picking enabled, nodes and line features take priority. The highest matching area priority wins, including over lower-priority edges. Within each priority the nearest edge wins, followed by the band with the smallest bounding box. Use `Shape.Inside(point, ring)` to test a closed ring directly.

For nodes, the fourth `Shape` constructor argument is `WayUses`. It counts visits by loaded ways, ignoring the final duplicate that closes a ring. Zero means a standalone point. One means a vertex shown on hover. Higher counts set `Shape.Shared`. Use `Shape.HoverOnly` to identify ordinary vertices and nodes shared only by distinct area boundaries. A line joining an area or a way revisiting a node keeps the junction visible. The default vertex layer uses `Camera.EditingZoom` and the Nodes setting.

Feature geometry and tags are immutable. `Nodes`, `Members` and `Shape.Points` are immutable arrays. Missing members are an empty array. The constructor copies its arrays and freezes the tags. A `with` expression can reuse unchanged fields. For tags, assign a fresh dictionary, which is frozen on assignment. Compare arrays by content with `SequenceEqual`.

The document exposes read-only `Items`, `Removed` and `Index.Shapes`. Use `Doc.Users(key)` for parent keys and `UndoCount` or `RedoCount` for history depth. These collections reflect live state. Read them on the UI thread. `Snapshot(false)` returns a detached array for file writing, including deletion records. Use `AnalyzeAsync` below for a snapshot of live objects only.

For a single update, `editor.Commit(items, focus, delete)` creates one undo step. For multiple edits, start a transaction **after** applying any pending form. This command sets a review tag on every selected feature in one step.

```csharp
plugin.Command(plugin.Id + ".review", editor =>
{
    if (editor.IsBusy || !editor.ApplyPendingEdits()) return;
    var batch = editor.Doc.BeginTransaction(plugin.Id);
    foreach (var key in editor.Selection)
    {
        if (editor.Doc.Find(key) is not { } feature) continue;
        var tags = new System.Collections.Generic.Dictionary<string, string>(feature.Tags)
        {
            ["fixme"] = "Review geometry"
        };
        batch.Put(feature with { Tags = tags });
    }
    editor.Commit(batch, editor.Selection);
});
```

Stage each key once with `Put(feature)` or `Delete(currentFeature)`. Include changed parents of deleted objects. Validation considers the final batch, so a new way may precede its new nodes. New missing references, conflicting deletions and invalid feature structure fail before the batch changes the map. Existing unresolved references in partial extracts may remain. This checks structural integrity. Implement domain-specific geometry rules in your plugin.

Abandon a batch by dropping it. Commit once on the UI thread. A changed revision, including a live merge or undo, invalidates a pending transaction. `editor.Commit(batch, selection)` also rejects a replaced document and refreshes the map and selection. Recompute stale work against the current data. For a standalone document, use `batch.Commit()` or `Doc.CommitBatch(updates, deletions)`. Direct document operations in a window still need `RefreshDocument()` and appropriate selection handling.

### Observe individual changes

Choose `plugin.OnDocumentChanged` when you need the actual objects that changed. Choose `plugin.On(EditorEvent.DocumentChanged, ...)` when you only need to refresh a control. For the new selection after a commit, wait for `SelectionChanged`.

```csharp
plugin.OnDocumentChanged((editor, change) =>
{
    foreach (var edit in change.Edits)
    {
        var key = (edit.After ?? edit.Before!).Key;
        PluginHost.Log($"{change.Revision} {change.Kind} {key} via {change.Origin}");
    }
});
```

`DocumentChange` arrives synchronously after indexes and history update, before the UI refresh and new selection. `Kind` is `Commit`, `Undo`, `Redo`, `Revert` or `Merge`. Use `AffectedKeys` for redraws, including parent ways of changed vertices. `Bounds` covers old and new indexed geometry in map coordinates and is null for changes with no indexed shape. The before and after values follow the direction of the operation. A missing object is null. A retained export deletion has `Action == "delete"`. Use the optional transaction origin to recognize your own work, including undo and redo. It is a caller-supplied label. `Doc.Revision` increases per nonempty batch, while `Doc.State` follows edit history. One download can produce several merge batches. A duplicate-only merge sends no batch.

Keep observers short. Schedule follow-up writes after notification returns. For UI updates, keep using `EditorEvent.DocumentChanged`, which runs on refresh. Use `DocumentReplaced` to rebuild caches and `DocumentSaved` to reset comparisons. The editor connects detailed listeners to the new document automatically.

## Register a mapping mode

Register any number of modes in `Configure`. To match the selector styling on a plugin flyout, add `"atlas-menu"` to its `FlyoutPresenterClasses`. Use a stable prefixed ID for favorites. The last registration of the same ID wins. The host starts in Standard and shows the selector and favorite buttons when modes exist.

```csharp
plugin.Mode(new EditorMode(plugin.Id + ".review", "Review",
    "Inspect features without the drawing toolbar", "home"), mode =>
{
    mode.Hide("drawing");
    mode.Command(plugin.Id + ".clear", editor => editor.Select(null));
    mode.Control(UiSlot.Tools, Ui.Btn("Clear selection",
        () => mode.Editor.Run(plugin.Id + ".clear")));
});
```

Read `editor.Modes` and `editor.ActiveMode`, listen for `EditorEvent.ModeChanged` and call `editor.ActivateMode(id)` or pass null for Standard. Check the return value. Pending tools or invalid edits can block switching. For disposable drawings, pass `new ToolOptions { DiscardOnModeSwitch = true }` and clear the draft in `Deactivate`. Switching modes then skips `CanLeave` for that tool. Ordinary tool changes and zooming to overview still check `CanLeave`. `EntryTool` chooses the tool on entry to detail. Use `mode.Tool(id, tool, options)` to register a tool for this activation. `mode.Control` and `Hide` work on fixed slots. `mode.Command` accepts a shortcut and can replace a command by ID, inheriting its binding by default. The editor reverses these contributions on exit, failed setup or close. Use `mode.OnExit` for subscriptions and temporary overlay handles.

To replace the standard drawing bar for a task, call `mode.Hide("drawing")` and add your own `mode.Control(UiSlot.Tools, toolbar)`. The original commands and shortcuts still work. Reuse them with `editor.CommandButton` and restore the normal bar automatically on exit. See the [Buildings toolbar](src/Desktop/Plugins/Bundled/Buildings/BuildingToolbar.cs).

For a separate area tool, reference Editing, declare `RequiresPlugin("editing")` and implement [IAreaDrawing](src/Desktop/Plugins/Bundled/Editing/IAreaDrawing.cs). Supply `Tags` and optionally project draft positions, add a closing corner or change selection after creation. Set `KeepActiveAfterDrawing` to true to start a fresh draft with the same tool after each commit. In the mode callback, register a fresh tool with its own ID.

```csharp
var factory = mode.Editor.RequireService<IAreaToolFactory>("editing");
mode.Tool("survey.water", factory.CreateAreaTool(this),
    new ToolOptions { DiscardOnModeSwitch = true });
```

Editing uses these choices only for that tool. The regular Area command stays unchanged. [Buildings](src/Desktop/Plugins/Bundled/Buildings/BuildingsPlugin.cs) uses this for Squared Area (`buildings.squared-area`, **4**). Rectangle (`buildings.rectangle`) follows it on the toolbar and defaults to **5**. Core's `PolygonUnion.Join` accepts projected vertices and candidate shapes, returning the single outline and IDs that share an edge or overlap in area. Point contact alone leaves shapes separate. A null result means the operation could not produce a simple ring.

## Register a primary map tool

Register one instance per window. This standalone example uses the selected snapping capability. It leaves wheel and pan events available to other plugins.

```csharp
using AtlasForge;
using Avalonia.Input;
using Avalonia.Interactivity;

[assembly: AtlasPlugin("example.inspect", "Inspect node", "1.0.0")]
[assembly: RequiresCapability("atlas.snapping", ">=1.0.0 <2.0.0")]

public sealed class InspectNode : IAtlasPlugin, IEditorTool
{
    System.Func<SnapQuery, SnapHit?> find = _ => null;

    public void Configure(PluginBuilder plugin)
    {
        var id = plugin.Id + ".inspect";
        plugin.On(EditorEvent.Ready, e => find = e.BindCapability<ISnappingService, SnapQuery, SnapHit?>(
            plugin.Id, "atlas.snapping", "Find", (provider, q) => provider.Find(e.Doc, q), null));
        plugin.Tool(id, this);
        plugin.Add(id, UiSlot.Tools,
            e => Ui.Btn("Inspect node", () => e.ActivateTool(id), "home"));
    }

    public void Input(Editor editor, RoutedEventArgs args)
    {
        if (args is not PointerPressedEventArgs press ||
            !press.GetCurrentPoint(editor.Surface).Properties.IsLeftButtonPressed) return;
        args.Handled = true;
        if (!editor.ApplyPendingEdits()) return;
        var query = new SnapQuery(editor.Camera.World(editor.Mouse), 10 / editor.Camera.Scale, press.KeyModifiers, NodesOnly: true);
        var hit = find(query);
        editor.Select(hit?.Key);
    }
}
```

`editor.Tools` lists registered IDs. Pass `isDefault: true` to `plugin.Tool` to choose the initial tool. The last default wins. Editing registers `editing.select` as the default alongside `editing.point`, `editing.way` and `editing.area`. `ActivateTool(id)` returns false for unknown IDs, a busy editor, invalid input or a blocked switch. By default a tool clears selection on entry and only works in detail mode. To change both, use `plugin.Tool(id, this, options: new ToolOptions(AllowOverview: true, PreserveSelection: true))`. Handlers with positive priority run first, followed by the active tool and then handlers at zero or below. Text boxes skip the active tool. Mark consumed input handled. Use `press.Pointer.Capture(editor.Surface)` for a drag and clear drag state in `CaptureLost`.

Implement optional `Activate`, `Cancel` and `Deactivate` methods for setup and cleanup. Editing binds Escape to `editor.CancelTool()`. By default, cancellation exits the tool. The active tool can consume the key first, cancel one step, or call `editor.FinishTool()` to exit. The default `CanLeave(editor, target)` blocks switches during a pending operation. Override it for custom checks. A null target means entering overview. A veto keeps the previous detail view. Overview-enabled tools stay active. Suspending and reactivating tools across the overview threshold preserves selection without firing a selection change. Explicit `FinishTool()`, document replacement and close deactivate directly. Call `MayDiscard()` before replacing a document. Implement `IPendingOperation` on the tool for unfinished work. Report `IsPending` so closing warns the user. Implement `CanCommit`, `Commit()` and `Cancel()` and optionally supply world positions in `PreviewPoints` for other overlays. Keep the actual preview on the tool and clear it during deactivation. Watch `ToolChanged` to refresh toolbar state.

For temporary geometry, return a `(Cell, Mesh)` from `IPendingOperation.PreviewMesh`. VectorMap draws fills, strokes and points alongside saved geometry. Use `editor.Map.BuildMesh(cell, shapes)` to include active styles and extra layers. For example, a measurement tool can build a line using `Mesh.Build(cell, [shape], editor.StyleResolver())`. Supply a new mesh when the geometry changes and call `editor.Map.RequestNextFrameRendering()`. Reuse the mesh between changes. Return null to clear it. Labels and picking stay outside this preview.

## Selection commands

To extend the standard geometry editor, reference its assembly and declare `RequiresPlugin("editing", ">=1.0.0")`. [GeometryTools](src/Desktop/Plugins/Bundled/GeometryTools/GeometryToolsPlugin.cs) shows how to register independent commands. Derive your edit from `SelectionEdit`. Register a `SelectionCommands<T>` handler with `Add` or `AddAsync`. Supply a cheap eligibility check over `MenuSelection`. Stage changes with `Put` and `Remove`, and set `Focus` to the resulting keys. The command rechecks the document revision, selection, mode and pending edits before applying one undo step. Use `unchanged` for short feedback in the existing selection counter. For topological junctions use `doc.IsJunction(node)` to count distinct ways. `Shape.Shared` also includes repeated visits by a single way.

For interactive edits, resolve `editor.RequireService<ISelectionEditor>("editing")` after startup. Use `Current` to inspect the selection and `Feedback` for short messages. Transform listens to `SelectionDrag` to start a tool and calls `BeginMotion` for the drag preview. Unsubscribe when the editor closes. Use `editor.FinishTool(preserveSelection: true)` to return to Select without changing the inspector.

## Run background work

For a new document, call `await editor.LoadDocumentAsync((doc, token) => doc.Merge(Osm.Open(path)), token)` on the UI thread and pass the returned document to `Replace` after checking for unsaved work. The callback runs on a worker. Mark UI-independent geometry, relation and priority rules with `workerSafe: true` to apply them during initial indexing. If a provider requires UI access, the editor applies the rules during replacement instead.

Use `map.ChangedSince(previousRevision, bounds)` to check a cached region, then advance your recorded revision. A reset or expired history forces a refresh. `LabelLayout.Update(map, measure)` does this automatically. Supply `LabelSpacing` to control guard distance, coverage and collision spacing.


```csharp
plugin.CommandAsync(plugin.Id + ".count", async (editor, token) =>
{
    var current = await editor.AnalyzeAsync((features, cancel) =>
    {
        var count = 0;
        foreach (var item in features)
        {
            cancel.ThrowIfCancellationRequested();
            if (item.Tags.ContainsKey("building")) count++;
        }
        return count;
    }, count => PluginHost.Log($"Buildings: {count}"), token);
    if (!current) PluginHost.Log("Map changed during analysis.");
});
```

Commands start on the UI thread. Await I/O directly. `AnalyzeAsync` copies the current live feature references on the UI thread, runs the analysis on a worker and calls the publisher back on the UI thread only for the same document and revision. It returns false for stale results. Keep UI objects out of worker code. For large jobs check cancellation regularly.

`await editor.RunAsync(id, token)` waits for a command and returns false on a missing command, failure or cancellation. `Run(id)` starts it immediately and reports whether it exists. The host records exceptions even after an await. A command that returns normally reports success, even if it cancelled its own document lifetime by opening a file. Throw via `token.ThrowIfCancellationRequested()` to report cancellation. The caller token and `editor.DocumentLifetime` cancel command work cooperatively. Replacing a document or closing the window ends that lifetime. Read the new token after replacement. Cancellation cannot interrupt arbitrary code or roll back an already committed edit. Continue to handle errors in your own Avalonia callbacks.

### Stream a selection or region

Use `await editor.AnalyzeRegionAsync<T>(title, analyze, publish, keys: editor.Selection, token: token)` for a fixed set of keys. Alternatively pass `bounds: worldRect` for indexed shapes entirely inside a world rectangle. Omitting both scopes snapshots all live features. The worker returns an enumerable of `AnalysisUpdate<T>`. Yield `new AnalysisUpdate<int>(0.5, 0, Publish: false)` to report halfway progress or `new AnalysisUpdate<int>(1, count)` to publish a result. Batch updates to keep the UI responsive.

The status bar shows progress and Cancel. Check the worker token regularly. Cancellation or document replacement throws `OperationCanceledException`. Publication runs on the UI thread. Changes affecting the keys or intersecting the region stop publication and return false. Region checks use conservative change bounds. Keep previews separate from committed changes and clear them on cancellation or a stale result. Commit once after success.

## Share work between plugins

A service is an object that one plugin shares with another in the same window. A contract is the interface they agree to use. Register `plugin.Service<IContract>(instance)` in `Configure`. Both plugins must reference the same interface from the same assembly. Copying its source into another DLL creates a different type.

| If you need… | Use |
| --- | --- |
| A particular provider | `editor.GetService<IContract>("provider.id")` returns null if missing. `RequireService<IContract>("provider.id")` throws if missing. |
| The provider chosen in Settings | Declare the capability and use `editor.GetCapability<IContract>(plugin.Id, "capability.id")`. Handle a null result. |
| All implementations | `editor.GetServices<IContract>()` returns a dictionary by plugin ID. `editor.ServiceTypes` lists all registered types. |
| The most recently registered implementation | `editor.GetService<IContract>()`. A later plugin can change which instance you receive. |
| The entry class itself | `editor.FindPlugin<IContract>()` returns the last active plugin implementing that interface. A service can be a separate object. |

Look up services in `Starting` or later. A required dependency starts first. With optional cycles, wait until `Ready` if you need both plugins to finish initialization. Unsubscribe from service events in `Closed`.

- The Snapping plugin supplies `ISnappingService`. Editing uses the selected provider when placing and dragging vertices. Without a provider, placement is free. `SnapQuery` uses world coordinates and a world radius. Exclude the moving node or extending way using `Moving` and `Extending`. Return a `SnapHit` with an existing node and segment zero, or a projected position on a way with the index of the second vertex. Implement `CreateSettings` to place a control in Editing settings. Editing owns all document changes.
- `IPresetSource` comes from Presets. Read its nullable `Catalog` and subscribe to `Changed` for updates. Tags sets `PickerAnchor` while the Feature type button is attached. Without an anchor the dropdown opens at the map surface.

### Keep form input safe

Implement `IEditBuffer` on the plugin entry class that owns the form. The editor checks that class when deciding whether a user can leave an edit. Return true from `HasPendingEdits` while the form contains changes. In `ApplyEdits()`, validate the input and write it to the document. Return false if the user needs to correct something. The editor includes pending edits in `Unsaved`. Before saving or switching selections, call `editor.ApplyPendingEdits()` and stop if it returns false.

Use `RefreshDocument()` after changing `Doc` directly to keep the current input and caret. Use `RefreshInspector()` to rebuild the selection panel and discard its controls.

## Work with files

Use `await editor.RunBusy(operation)` to keep two file tasks from overlapping. If the editor is busy it skips the new operation. Your task starts on the UI thread. Move slow file parsing and writing to a worker.

**Opening a map**

1. Ask the user to choose a file. `Osm.Open(path)` reads OSM XML and accepts gzip files ending in `.gz`. `Osm.Read(stream)` expects uncompressed XML.
2. Load into a new `Document` using `doc.Merge(features)`. This adds unseen objects without creating undo history. Keep the current map open if loading fails.
3. Back on the UI thread, call `await editor.MayDiscard()`. Stop if the answer is false. Then call `editor.Replace(doc, name, download: false)` for a local file. Replacement immediately drops the old document and cancels its background work.

To add downloaded data to the current map instead, call `await editor.MergeAsync(items, token)` on the UI thread. It keeps existing keys and merges in batches. Cancellation stops future batches. Earlier batches remain.

**Saving and exporting**

Check `editor.PendingOperation` for unfinished work and apply pending edits before saving. Use the same `diff` value for `Snapshot` and `Osm.Save`.

| Goal | Data to capture on the UI thread | After the file is written |
| --- | --- | --- |
| Save a full .osm file | `doc.Snapshot(false)` and `doc.UnsavedChanges.ToArray()` taken together. Add `using System.Linq;` for `ToArray`. | If the same document is open, call `editor.MarkSaved(changes, name)` with the captured changes. Later edits stay unsaved. |
| Export a .osc change file | `doc.Snapshot(true)` includes the export actions and deletion records. | Leave the saved state alone. An export does not save the full map. |

`doc.Dirty` compares live content to the last full save. `doc.Changes` counts objects in the export queue. After a full save, the first can be false while the second is positive. `editor.Unsaved` also includes unfinished drawings and pending form input.

**File → Download area** (`files.download`, Ctrl+D) works with Live paused or disabled. Drag a rectangle in either direction and release to merge missing objects. Escape cancels the selection or pending request. **File → Clear map data** (`files.clear`, Ctrl+Alt+Shift+X) prompts before discarding unsaved work, resets the document and pauses automatic downloads. It leaves files on disk unchanged.

See [FilesPlugin](src/Desktop/Plugins/Bundled/Files/FilesPlugin.cs) for file pickers and error handling. For your own prompts, `await editor.Ask(title, message, ok, cancel)` returns true only when the user confirms. Use `await editor.Alert(title, message)` for a one-button message.

**Session recovery**

Files starts a compressed checkpoint after the first unsaved edit. It then appends committed edits, undo, redo, reverts and downloads to a recovery log as the editor processes them. Each editor owns a separate copy under the Files plugin’s `recovery` directory. Once the log reaches 8 MiB, Files consolidates it into a new checkpoint between batches, at most once every 30 seconds. A successful full save that leaves no edits, a return to the clean state, document replacement or confirmed close removes the copy. Export leaves it intact.

After an interruption, choose **Restore**, **Later** or **Discard** at startup. Opening a file from the command line takes precedence. **File → Recover session** (`files.recover`) reopens the prompt. Restoration brings back the map, its undo and redo history, camera, selection and local or connected mode, including paused downloads. Restored edits remain unsaved. A crash can lose work still queued or being written. Unfinished drawings and unapplied form input are outside the document.

For independent copies, call `var write = doc.CaptureCheckpoint();` on the document thread and `write(stream)` on a worker. Call `copy.LoadCheckpoint(stream)` on a fresh document, optionally inside `editor.LoadDocumentAsync` for worker indexing. The checkpoint includes the saved baseline and OSM export queue. To bring a copy up to date, collect consecutive changes from `OnDocumentChanged`, call `Document.WriteChanges(stream, changes)` and use `copy.ReplayChanges(stream)` on the matching detached copy. Take a new checkpoint after a full save. Discard the copy if replay fails. All four operations leave streams open. Use trusted local data only.

To exercise a real process interruption, run the Release diagnostics with `--smoke --recovery-write --large` from an empty scratch directory. Only the diagnostic editor terminates itself. Run `--smoke --recovery-read` in the same directory and check `results.txt`. Add `--during-write` to the first run to edit during checkpoint capture or `--buildings` to use a dense grid of tagged ways.

## Build a mesh

A mesh contains the geometry and labels for one square of the map, called a cell. Keep `Label.Position` at the feature anchor. Pass the unpadded text size to `LabelLayout.Update` through its measurement callback. Use `label.Background(camera.Screen(label.Position), textSize)` to draw at the same location the layout checked.

Choose `FeatureStyle.Marker` in a `MapStyle` rule. `LabelMarker.None` centers text at the anchor. `Existing` protects a symbol drawn by another layer even if the label loses a collision. `Overlay` asks Display to draw a selectable dot only when the label fits. `Mesh.Build` copies the marker mode, half of `Size` and `LabelGap` into `Label.Marker`, `MarkerRadius` and `Gap` in logical pixels. VectorMap uses existing symbols for nodes, ten-pixel overlay dots for areas and a four-pixel gap above both. Its mesh builder increases the gap for standalone nodes with pins. The `vector.icons` overlay draws and hit-tests those pins independently of text.

This rule adds a dot to named ferry routes using the bundled Display plugin.

```csharp
plugin.MapStyle("review.ferries", 100, (shape, style) =>
    shape.Data.Get("route") == "ferry" && style.Label is { Length: > 0 }
        ? style with { Marker = LabelMarker.Overlay, Size = 12, LabelGap = 6 }
        : style);
```

Use a style rule to suppress label candidates. An observer can collect statistics without wrapping the mesh builder.

```csharp
plugin.MapStyle("review.hide-text", 100, (_, style) => style with { Label = null });
long triangles = 0;
plugin.MeshObserver("review.stats", (_, mesh) =>
    System.Threading.Interlocked.Add(ref triangles, mesh.Fills.Length / 3));
```

Use `plugin.MeshBuilder("review.geometry", (cell, shapes) => Mesh.Build(cell, shapes, style))` to replace geometry generation. Capture the style resolver on the UI thread before rendering. The host resolves contributions after initialization. Use `plugin.MeshBuilder("review.geometry", editor => { var paint = editor.StyleResolver(); return (cell, shapes) => Mesh.Build(cell, shapes, paint); })` to capture services before Ready. Builders can run concurrently on workers and synchronously for previews. Keep previews cheap. The last distinct builder takes precedence, with earlier IDs available on failure. Reusing an ID replaces it. Use `RemoveMeshBuilder(id)` to suppress one. Repeated failures suspend a builder until retry. Observers run on workers after successful cell builds, never for previews. Cancellation skips pending observers. The editor drains running callbacks before plugin teardown. Rebuilds requested during startup are dispatched after Ready. Treat the mesh as immutable and keep UI access out of both callbacks. Use `RemoveMeshObserver(id)` to suppress an earlier observer. The scheduler prioritizes visible cells, coalesces edits and publishes completed cells incrementally. On failure it preserves the last successful cell. Use **Retry callbacks** in plugin settings to retry suspended work.

For style changes after startup, call `editor.Doc.Index.InvalidateAll()` and then `editor.Map.Rebuild(editor.Doc.Index)` on the UI thread. Set `FeatureStyle.BandPadding` in world units for open or inverted area ribbons. `new LabelLayout(eligible)` accepts a predicate on label and zoom. The default permits all candidates. Display supplies the standard text and zoom limits.

To temporarily replace map features with an overlay, keep the handle returned by `editor.Doc.Index.HideShapes(keys)`. Call `editor.Map.Rebuild(editor.Doc.Index)` after hiding and again after disposing the handle. Only affected cells need rebuilding. Their `CellShapes` snapshots omit the keys until all handles covering them are disposed. Picking and document data stay available. Include any dependent ways and relations you want to replace. Overlays reading the index directly can check `editor.Doc.Index.IsHidden(key)` before drawing.

For a custom [Mesh](src/Rendering/Geometry/Mesh.cs), keep bounds and label positions in world coordinates. Subtract `cell.Origin` from fill vertices and stroke endpoints before converting to floats. Use `Mesh.Rgb(0xFF8800)` to pack a color. For the default inner band, populate `FillRings` with each source shape, its exclusive end index in `Fills` and an `Open` flag in triangle order. Use false for closed rings. A `MultipartShape` with open paths uses a separate entry with true for their one-sided band. Group rings and `AreaOutlines` by ascending `Shape.AreaPriority`. Each `AreaLayers` entry records the priority, exclusive end offsets in `Fills` and `AreaOutlines`, and optional `FillPattern`. Start a new entry when the priority or pattern changes. Omit the array for an unpatterned mesh at priority zero. Leave `FillRings` empty for solid fills. Group strokes by `StrokeLayer`. `Starts` holds the first offset for each layer, plus a final offset equal to `Lines.Length`.

## Draw on the GPU

Only enable plugins you trust. They run inside AtlasForge with access to your files and the graphics driver. A slow shader can freeze the display or trigger GPU recovery. Start with `--safe-mode` to skip imported plugins if the app stops opening.

This plugin draws a translucent orange triangle over the map. Use the same project file as the first example. Put shader text inside the DLL as strings or embedded resources so it travels with the plugin.

```csharp
using AtlasForge;
using AtlasForge.Rendering;
using Silk.NET.OpenGLES;

[assembly: AtlasPlugin("example.marker", "Triangle", "1.0.0")]

public sealed class Marker : IAtlasPlugin
{
    public void Configure(PluginBuilder p)
    {
        p.Shader("marker.triangle", """
            void main() {
                vec2 p = gl_VertexID == 0 ? vec2(-0.1, -0.1)
                       : gl_VertexID == 1 ? vec2(0.1, -0.1) : vec2(0.0, 0.1);
                gl_Position = vec4(p, 0.0, 1.0);
            }
            """, """
            out vec4 result;
            void main() { result = vec4(0.8, 0.4, 0.0, 0.8); }
            """);
        p.RenderPass("marker.overlay", 400, () => new Triangle(), "marker.triangle");
    }

    sealed class Triangle : IRenderPass
    {
        public void Draw(RenderFrame frame)
        {
            frame.Gl.UseProgram(frame.Programs["marker.triangle"]);
            frame.Gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
            frame.Map.Draws++;
        }
    }
}
```

### Draw a layer or change a style

Use `Overlay` for Avalonia drawing above the GPU and overview tiles. Coordinates are logical pixels. Call `e.Surface.InvalidateVisual()` after your state changes. Controls added through `UiSlot.Map` appear above these layers.

Display adds the click-through `display.renderingStats` control here. Enable **Rendering statistics** in Display settings. It refreshes every half second:

- **Map** counts GL submissions using `e.Map.FrameCount`. **Window** counts Avalonia compositor callbacks, including overlay and overview updates. Both rows show FPS and the average interval. The meter keeps sampling the window while idle without requesting map draws, so a stationary map can show 0 FPS.
- **Peak map gap** shows the longest observed interval between consecutive map draw starts. An idle sampling period resets the baseline. Gaps can include pauses between inputs.
- **Input → draw** averages the time from the latest pointer event that updated the view to `e.Map.FrameStart` for the next draw. This measures application latency up to the start of rendering. It excludes device, GPU and display latency.
- `CpuMs`, `Draws` and `Visible` describe the latest map frame. Turning off the meter stops its timer and compositor requests. To exercise the readout offline, run diagnostics with `--smoke --benchmark --sweep --drag-pan --render-stats --offline`.

```csharp
plugin.Overlay("review.marker", 350, (e, dc) =>
{
    if (e.Camera.Overview) return;
    var center = e.Camera.Screen(e.Camera.Center);
    dc.DrawEllipse(Avalonia.Media.Brushes.Gold, null, center, 4, 4);
});
```

Lower orders draw first. The defaults are `editing.selection` at 175, `vector.icons` at 185, `display.labels` at 200, `editing.draft` at 400 and `navigation.scale` at 500. Node pins and labels draw above hover and selection highlights. Reuse an ID to replace a layer or call `plugin.RemoveOverlay(id)`.

To measure overlay cost, set `ATLASFORGE_BENCHMARK_OSM` to the absolute path of an uncompressed OSM XML extract with a `bounds` element. Build `tests/AtlasForge.Diagnostics` in Release. Run `bin/diagnostics/Release/net10.0/AtlasForge.Diagnostics.dll` from a writable scratch directory with `--smoke --benchmark --profile-overlays`. The default zoom is 17.6. Add `--wide` for 15.5 or `--detail` for 18.4. The diagnostic writes `preview.png` and appends timings to `results.txt`.

Recording times cover each drawing callback on the UI thread. To include the cost of rendering its commands, repeat the same pan with `--skip-overlay=vector.icons` or another overlay ID and compare frame intervals. Repeat the flag to skip several overlays. This diagnostic keeps GL passes and plugin settings unchanged. Use `--smoke --benchmark` without profiling for a final comparison through the normal overlay dispatcher.

Add `--sweep` to pan 240 logical pixels to either side over four cycles. This exercises repeated placement and node updates over 240 intervals. Add `--long-pan` alongside `--sweep` for 20 cycles (1,200 intervals) to catch delayed collections. The log includes approximate process allocations, allocations on the frame callback thread, collection counts for generations 0/1/2 and peak and total GC pause times. For a dense synthetic scene, unset `ATLASFORGE_BENCHMARK_OSM` and use `--smoke --benchmark --stress --dense --sweep` to include 3,600 named points. Each benchmark overwrites `intervals.csv` with one frame interval in milliseconds per line in capture order. The first-frame log reports time from `Main` to the first nonempty GL frame. Pan counters start once the full scene is ready. Compare mesh readiness and the first ten intervals as well as the later maximum and counts above 16.67 and 33.33 ms.

Pass an optional `pick` callback to `Overlay` or `RegisterOverlay` to make a decoration selectable. Return a feature key only where the decoration is visible. Return null to let lower layers respond. Replacing, removing or disposing the overlay also removes its hit test. Tools can call `editor.PickOverlay(position)` to query in reverse drawing order, optionally filtering by `Kind`. Editing checks overlays before geometry in Select mode and keeps snapping independent.

```csharp
// Draw a clickable badge next to a feature identified by a known key.
void AddBadge(PluginBuilder plugin, AtlasForge.Core.Key key)
{
    Avalonia.Point? Center(Editor e) =>
        !e.Camera.Overview && e.Doc.Index.Shapes.TryGetValue(key, out var shape)
            ? e.Camera.Screen(shape.Box.Center) + new Avalonia.Point(16, 0)
            : null;
    plugin.Overlay("review.badge", 350, (e, dc) =>
    {
        if (Center(e) is { } p)
            dc.DrawEllipse(Avalonia.Media.Brushes.Gold, null, p, 6, 6);
    }, pick: (e, point) =>
        Center(e) is { } p && (point - p).ToVector().Length <= 6 ? key : null);
}
```

Use `MapStyle` to change one aspect of the vector map. VectorMap supplies `vector.default` at order 0. Each rule receives the result of the previous rule. Return the unmodified style for other features.

```csharp
plugin.MapStyle("review.roads", 100, (shape, style) =>
    shape.Data.Get("highway") == "residential"
        ? style with { Stroke = style.Stroke with { Color = 0xFF8800 } }
        : style);
```

Rules run concurrently on mesh workers. Keep them free of UI access. Colors are RGB integers. Use `Fill` for areas, `Point` and `Size` for nodes, and `Label` and `Priority` for text. Set `Label` to null to hide it. Use `RemoveMapStyle(id)` to remove a rule. If you supply your own mesh builder, capture `var style = editor.StyleResolver();` once and call `Mesh.Build(cell, shapes, style)`. Without VectorMap, a renderer can register its own `MeshBuilder`.

### Add a ribbon pattern

Create a shared `AtlasForge.Rendering.FillPattern` in `Configure` and select it in a `MapStyle` rule. This example draws diagonal stripes on park ribbons, including multipolygons.

```csharp
var stripes = new FillPattern(12, 12, (x, y) =>
    (x + y) % 12 < 2 ? Avalonia.Media.Color.FromArgb(140, 29, 81, 62) : default);

plugin.MapStyle("example.park-stripes", 100, (shape, style) =>
    shape.IsArea && shape.Data.Get("leisure") == "park"
        ? style with { Pattern = stripes }
        : style);
```

Width, height and sample coordinates use logical pixels measured from the tile's top left. The constructor samples the callback once per texel at double resolution. Return transparent pixels to reveal the underlying `Fill`. The optional `imageryFill` color replaces that base tint over imagery. Set `Pattern = null` to clear an earlier rule's pattern. VectorMap clips the repeated tile to the same band as the fill, including around holes. See [MapPatterns.cs](src/Desktop/Plugins/Bundled/VectorMap/MapPatterns.cs) for the default styles. VectorMap embeds 28 iD tiles, including variants for `leaf_type`, `wetland`, `water` and cemetery `religion`. It uses the first matching rule in this order — `amenity`, `landuse`, `leisure`, `natural`, `golf`, `surface`. Buildings and building parts skip the default patterns.

For stitched multipolygons the rule receives a shape with the relation's tags, the first closed ring (or first open path if none have closed) in `Points` and the full bounds in `Box`. VectorMap uses the resolved fill, pattern and outline for the assembled geometry. Keep these callbacks thread-safe. They run on the same mesh workers as ordinary way styles.

### Provide map data or tiles

See [the source interfaces](src/Desktop/Plugins/MapSources.cs) and [Live](src/Desktop/Plugins/Bundled/Live/LivePlugin.cs). Register an implementation using `plugin.DataSource(source)` or `plugin.TileSource(tiles)` in `Configure`. Each has one active provider per window. The last registration of each type is the initial choice. Users can switch providers from View. Use `LoadAfter("live")` to replace the defaults. `GetServices<IDataSource>()` lists providers by plugin ID.

- For explicit OSM requests use `MapRequests.Shared.Fetch(worldBounds, token)` or `FetchObject(key, token)` on a worker, then call `editor.MergeAsync(items, token)` on the UI thread. Capture the document lifetime before starting. Both operations share request spacing and server cooldowns across windows. Cancellation leaves accepted batches visible. Only opt into `maxSubdivisionDepth: 2` to retry oversized regions as smaller requests, as Live does for tiles.
- Live provides the optional `atlas.feature-loading` capability at version 1.0.0. Declare `OptionalCapability("atlas.feature-loading", ">=1.0.0 <2.0.0")` and resolve `editor.GetCapability<IFeatureLoader>(plugin.Id, "atlas.feature-loading")`. To follow the source selected in View, use `editor.DataSourceId is { } id ? editor.GetService<IFeatureLoader>(id) : null` and resolve again after `SourceChanged`. Relations uses this lookup for missing relation members and refreshes links as local or live availability changes. On a connected map with the active source online, call `await loader.LoadAsync(key, editor.DocumentLifetime)` on the UI thread for a published object. For example, a bookmark plugin can load a saved way by ID before selecting it. The provider merges available geometry without replacing local data. Check for missing dependencies before fitting the view. Live uses the same queue and cooldown as map downloads.
- `IDataSource` receives view updates. Set `editor.IsLocal = false` when starting a connected map. Respect `IsLocal` and `Online` before requesting data. Use `MergeAsync` on the UI thread, cancel outstanding requests in `Reset` on document replacement, and release timers and network resources in `Closed`.
- `IDataSource.CaptureCoverage()` returns a snapshot predicate for projected positions with fully loaded data. Capture on the UI thread and make the predicate safe to call from a worker without I/O. Return null if unknown. For example, a statistics plugin can omit unobserved cells when calculating feature density.
- Independent layers manage their own network settings. Live data pauses editable OSM requests. Overview tiles and Satellite continue to load in their respective zoom ranges. Use `Network.Create(maxConnectionsPerServer)` for a provider-specific connection limit and bound concurrent requests separately for HTTP/2.
- `ITileSource.UseOverview(camera)` chooses the zoom boundary. Local documents stay editable. Use `ViewChanged` to request tiles, expose `IsReady` for labels, and paint cached results in `Draw`. The host draws this layer only in overview. Invalidate the surface when new images arrive.
- Register `plugin.Service<IBackgroundLayer>(layer)` to let VectorMap reduce polygon opacity when your background is active. Imagery uses this for its satellite layer. Display publishes `IVertexDisplay` for node visibility. Call `NodeDetail(camera.Zoom)` for the current map symbols. A null result hides them. Values range from 0 for minimum detail to 1 for full detail. Check `ShowHoverHandles` separately when drawing hover feedback. A provider can vary detail independently of hover behavior. Subscribe to `Changed` to invalidate overlays and unsubscribe on close. Display owns the mode names, saved choice and zoom thresholds. VectorMap applies the requested detail to both vertex and tagged point layers. Without Display it draws tagged points and omits untagged vertices.
- Navigation restores the camera in `Opening` and schedules saves on `RememberView`. Use `View(false)` for temporary moves. A replacement can handle these events and flush on `Restarting` and `Closed`.

### Choose what to change

| Pass and shader ID | Order | What it draws |
| --- | ---: | --- |
| [imagery](src/Desktop/Plugins/Bundled/Imagery/ImageryPass.cs) | 100 | Satellite tiles |
| [fill](src/Desktop/Plugins/Bundled/VectorMap/FillPass.cs) | 200 | Area fills and boundaries by priority, using the fill and line shaders |
| [line](src/Desktop/Plugins/Bundled/VectorMap/StrokePass.cs) | 300 | Roads, outlines and nodes |
| [vector.relations](src/Desktop/Plugins/Bundled/VectorMap/RoutePass.cs) | 350 | Route ways using the `routes` shader |

- **Change colors or vertex positions** with `p.Shader(id, vertex, fragment)`. Use an existing shader ID and preserve the attributes and uniforms its pass supplies. See the [vector](src/Desktop/Plugins/Bundled/VectorMap/Shaders) and [imagery](src/Desktop/Plugins/Bundled/Imagery/Shaders) stages. Omit `#version`. AtlasForge supplies GLSL 330 core or ES 300.
- **Insert a layer** with `p.RenderPass(id, order, create, ...shaderIds)`. Use a new ID and order 250 to draw over polygons and under roads. Declare every program you use. A pass can use several programs or none. Only programs requested by active passes are linked.
- **Replace a pass** by registering its ID with your own factory. Use `p.RemoveRenderPass("line")` to hide strokes entirely. Shader IDs and pass IDs are independent. The last registration for each ID wins.
- **Replace all map drawing** by removing all four passes and adding your own. You can clear the framebuffer yourself, draw offscreen and run multiple passes. Avalonia controls, labels and overview tiles sit above the GL surface. Register a tile provider that returns false from `UseOverview` to keep the GPU surface visible at every zoom.

### Use the context safely

`Draw` receives the current camera and meshes through `frame.Map`. The framebuffer and viewport are ready. Width and height are physical pixels. Camera coordinates use logical pixels. Each pass gets a private vertex array and premultiplied alpha blending. Restore any extra state you change, including pixel storage, texture units, samplers and buffer bindings. The context is shared.

Create buffers and textures in `Draw` when you first need them. Delete them in `Release(GL gl)`. If the context disappears, `ContextLost()` runs instead. Drop references there without calling GL. The factory creates a fresh instance when rendering resumes. Never dispose the host GL object, programs or vertex array. A thrown draw exception stops that pass for the rest of the context.

Look up programs and uniform locations each frame. In Debug, pass a directory as the fourth argument to `Shader` to watch `<id>.vert` and `<id>.frag`. A bad live edit keeps the last good programs. On startup, a failed override falls back to an earlier definition when available. A missing program skips only passes that require it. Check **Settings → Plugins** for startup errors.

## Wrap a command

Register middleware inside `Configure`. Wrappers apply to the final binding, including commands replaced later. Earlier wrappers run on the outside. This example skips saving while the editor is busy.

```csharp
plugin.WrapCommand("Save", async (editor, next, token) =>
{
    token.ThrowIfCancellationRequested();
    if (editor.IsBusy) return;
    await next();
    PluginHost.Log("Save command returned.");
});
```

Await `next()` once or omit it to veto the operation. Calling `editor.Run("Save")` inside the wrapper would re-enter the same chain. A completed wrapper can suppress a command without throwing. Use `DocumentSaved` to observe actual saves, since users can cancel a file picker.

## Initialize and shut down

Implement `IPluginLifecycle` alongside `IAtlasPlugin` when asynchronous setup is necessary. AtlasForge configures contributions first. For each plugin in dependency order it invokes `Starting` and awaits `Task InitializeAsync(Editor editor, CancellationToken token)` before creating the window layout. Keep controls that require a complete layout in `Ready`. A startup exception withdraws the plugin's registrations, blocks required dependents and allows independent plugins to continue. Optional consumers must check availability. The host cannot undo arbitrary external effects of plugin code.

Inspect `editor.GetPluginState(id)` for Discovered, Configured, Initializing, Ready, Stopping, Stopped or Failed. Unknown IDs return null. Plugin readiness can precede the window’s Ready event.

On close the host cancels document work, then runs `Closed` and awaits `Task ShutdownAsync(CancellationToken token)` for each plugin in reverse order. The shutdown token requests cancellation after ten seconds. Cancellation is cooperative. Support cleanup after partial initialization. Avoid acquiring resources in `Configure`, which also runs in headless mode.

## Headless commands

In `Configure`, register a command such as

```csharp
plugin.CliCommand("count", (args, token) =>
{
    token.ThrowIfCancellationRequested();
    System.Console.WriteLine(args.Length);
    return System.Threading.Tasks.Task.FromResult(0);
});
```

After enabling the plugin, run `dotnet AtlasForge.dll --plugin example.center count a b` or use the installed executable. Only the selected plugin and its enabled dependency graph configure. No editor, window events or lifecycle callbacks run. Arguments following the command are passed through. Ctrl+C requests cancellation. Return a process exit code. Safe mode still excludes imported plugins.

## Package private dependencies

For a multi-file distribution, create a ZIP named `Example.afplugin`. Keep one entry DLL at the root. Its assembly attributes are the package manifest. Use forward slashes and keep the following directories at the archive root.

```text
Example.dll
lib/Example.Geometry.dll
assets/styles/roads.json
runtimes/win-x64/example.dll
runtimes/linux-x64/libexample.so
```

Use `lib/` for private managed DLLs named after their assemblies. Leave host libraries and other plugins out of the package. Native libraries are materialized in a temporary directory for the current runtime on demand. Use a simple library name for P/Invoke. Open assets with `using var stream = plugin.OpenAsset("styles/roads.json");` and handle a null result. The archive and its expanded contents each have a 256 MiB limit and there can be at most 4,096 entries. Changing any archive bytes requires renewed approval. Managed and native code run with the user's permissions.

## Migrate an existing plugin

SDK 2 changes method signatures and enum values. Rebuild against 2.0.0 and declare `RequiresApi(">=2.0.0 <3.0.0")`. Keep plugin and capability versions independent. The test suite compares the three SDK assemblies with `tests/AtlasForge.Tests/PublicApi.txt`. Review changes before updating this baseline. Set `ATLASFORGE_WRITE_API` to an absolute scratch file path and run `dotnet test AtlasForge.slnx -c Release --filter PublicSdkMatchesReviewedSurface` to generate a candidate. Clear the variable before running the comparison.

Rebuild against the updated SDK. The existing keybind IDs, view file and preference keys still work. Update these calls in source before rebuilding.

| Previous API | Current API |
| --- | --- |
| `SetMode(Tool.Point)` | `ActivateTool("editing.point")`. Check the return value because the provider may be disabled. |
| `Mode`, `Draft`, `Drag` and `DragAt` | Read `ActiveTool` and `PendingOperation`. Keep preview state on the tool. |
| `ShortcutScope.Tags` and `ShortcutScope.Presets` | Use `TextInput` or `Named("presets.picker", true)`. Use `Overlaps` to compare scopes. |
| Assigning `SidePanel` | Register a panel and call `RefreshPanels()`. |
| `Map.Imagery` and `Map.Nodes` | Read `GetServices<IBackgroundLayer>()` and `GetService<IVertexDisplay>()`. |
| `Downloads` and `OverviewTiles` | Use `DataSource` and `TileSource`. A provider may be absent. |
| `Mesh.Build(cell, shapes)` | Supply a third argument from `editor.StyleResolver()` or a custom style function. |

## Build a bundled plugin separately

Each bundled folder contains a project and a [manifest](src/Desktop/Plugins/Bundled/Editing/Manifest.cs). Build one from the repository root with the following command.

```sh
dotnet build src/Desktop/Plugins/Bundled/Editing/Editing.csproj -c Release
```

The result is `src/Desktop/Plugins/Bundled/Editing/bin/Release/net10.0/AtlasForge.Bundled.Editing.dll`. The application build copies the bundled DLLs to `Bundled/` beside the executable. Publish keeps this directory external even with `PublishSingleFile=true`. Distribute the directory with the executable. The app recognizes installed bundled files from a fixed list. Additional plugins belong in the user import flow.

A bundled plugin can also be installed as an import in a host without that bundled copy. To run a fork alongside an installed copy, give the fork a distinct manifest ID and assembly name. Disable the original when both would handle the same events. Rebuild old plugins against `AtlasForge.PluginApi` and add a manifest. Replace direct collection writes with transactions, history stack reads with counts and assignments to Doc with Replace. Use ActivateTool for tool changes.

Use `plugin.EmbeddedShader(GetType().Assembly, "line")` with resources named `AtlasForge.Shaders.line.vert` and `AtlasForge.Shaders.line.frag`. The shared [build properties](src/Desktop/Plugins/Bundled/Plugin.props) set the resource names. Presets embeds its own catalogs.

| Folder | ID | Optional providers |
| --- | --- | --- |
| Files | `files` | — |
| Changes | `changes` | `vector-map` |
| Live | `live` | — |
| Navigation | `navigation` | `live` |
| Search | `search` | `live` |
| Editing | `editing` | `atlas.snapping`, `atlas.area-style` |
| Transform (requires `editing`) | `transform` | — |
| Refinement (requires `editing`) | `refinement` | — |
| Clipboard (requires `editing`) | `clipboard` | — |
| AreaTools (requires `editing`) | `area.tools` | — |
| GeometryTools (requires `editing`) | `geometry.tools` | — |
| Topology (requires `editing`) | `topology` | — |
| Relations | `relations` | Active map source's `IFeatureLoader` |
| Validation | `validation` | `presets` |
| ValidationPanel | `validation.panel` | Registered validation rules |
| Snapping | `snapping` | — |
| Buildings (requires `editing`) | `buildings` | `presets` |
| Tags | `tags` | `presets` |
| Presets | `presets` | — |
| VectorMap | `vector-map` | — |
| Display | `display` | `vector-map` |
| Imagery | `imagery` | |
| Shortcuts | `shortcuts` | — |

### What the bundled plugins own

The editor supplies the window, map surface, document, selection, settings shell and event routing. Each plugin below has one instance per window. A disabled plugin creates no controls and registers no callbacks.

| Plugin | Responsibilities |
| --- | --- |
| [Files](src/Desktop/Plugins/Bundled/Files/FilesPlugin.cs) | File pickers, startup file, OSM read, save, export, manual area download, clear map data and session recovery |
| [Changes](src/Desktop/Plugins/Bundled/Changes/ChangesPlugin.cs) | `changes.review` status button, `changes.panel` dock and `changes.overlay` map diff |
| [Validation](src/Desktop/Plugins/Bundled/Validation/ValidationPlugin.cs) | `validation.osm` checks for tags, geometry, relations and road connectivity, with optional Presets geometry and name checks |
| [Live](src/Desktop/Plugins/Bundled/Live/LivePlugin.cs) | Download switch, tile requests and editable data requests |
| [Navigation](src/Desktop/Plugins/Bundled/Navigation/NavigationPlugin.cs) | Pan, zoom, world view and overview gestures |
| [Search](src/Desktop/Plugins/Bundled/Search/SearchPlugin.cs) | [Local tag search](README.md#search-loaded-data) and selection via `search.local` (Ctrl+F). The `search.local.history` preference stores the draft, options and 20 recent queries. Photon autocomplete, recent places and fitting worldwide results via `search.open` (Ctrl+Shift+F) |
| [Buildings](src/Desktop/Plugins/Bundled/Buildings/BuildingsPlugin.cs) | Building mode, drawing defaults, alignment, rectangle unions and configurations |
| [Editing](src/Desktop/Plugins/Bundled/Editing/EditingPlugin.cs) | Drawing, node dragging, selection, previews, deletion, undo and redo |
| [Transform](src/Desktop/Plugins/Bundled/Transform/TransformPlugin.cs) | Move selections, rotate, reflect, nudge and scale |
| [Refinement](src/Desktop/Plugins/Bundled/Refinement/RefinementPlugin.cs) | Refine ways and adjust segments |
| [Clipboard](src/Desktop/Plugins/Bundled/Clipboard/ClipboardPlugin.cs) | Copy, paste and duplicate geometry |
| [Reshape tools](src/Desktop/Plugins/Bundled/GeometryTools/GeometryToolsPlugin.cs) | Square, straighten, circularize, distribute and draw arcs |
| [Area tools](src/Desktop/Plugins/Bundled/AreaTools/AreaToolsPlugin.cs) | Split, clip, subtract, intersect and update multipolygons |
| [Topology](src/Desktop/Plugins/Bundled/Topology/TopologyPlugin.cs) | Joins, splits, intersections, disconnect, reverse and replace membership |
| [Relations](src/Desktop/Plugins/Bundled/Relations/RelationsPlugin.cs) | Browse relations, edit members and navigate missing references |
| [Snapping](src/Desktop/Plugins/Bundled/Snapping/SnappingPlugin.cs) | Node and segment targeting for drawing and dragging |
| [ValidationPanel](src/Desktop/Plugins/Bundled/ValidationPanel/ValidationPanel.cs) | Issue list, incremental checks and full scans |
| [Tags](src/Desktop/Plugins/Bundled/Tags/TagsPlugin.cs) | Single-feature tag form (tags), group editor (tags.multiple), validation, connected ways and pending edits |
| [Presets](src/Desktop/Plugins/Bundled/Presets/PresetsPlugin.cs) | Catalog, preset picker, updates and notifications to the tag form |
| [Vector map](src/Desktop/Plugins/Bundled/VectorMap/VectorMapPlugin.cs) | Building priority, polygon and stroke shaders, visible chunks, vertex buffers and draw calls |
| [Display](src/Desktop/Plugins/Bundled/Display/DisplayPlugin.cs) | Labels, nodes and rendering statistics under Settings → Display (page ID `display`) |
| [Imagery](src/Desktop/Plugins/Bundled/Imagery/ImageryPlugin.cs) | Esri World Imagery, starred sources (`imagery.favorites`), alignment, shaders, credits and cleanup |
| [Shortcuts](src/Desktop/Plugins/Bundled/Shortcuts/ShortcutsPlugin.cs) | Shortcut preferences, key editor and gesture list |

### Measure performance

Build `tests/AtlasForge.Diagnostics` in Release. From a scratch directory such as `bin/verify-ui`, run the following workloads separately. Each appends to `results.txt`.

```sh
dotnet ../diagnostics/Release/net10.0/AtlasForge.Diagnostics.dll --test --scale
dotnet ../diagnostics/Release/net10.0/AtlasForge.Diagnostics.dll --smoke --benchmark --dense
dotnet ../diagnostics/Release/net10.0/AtlasForge.Diagnostics.dll --smoke --benchmark --large-area --sweep
```

Forced collections in the scale and workflow runs estimate managed retention. The scale run separates feature storage from document and index overhead. The workflow reports mesh array sizes and document liveness after replacement. GPU memory and native allocations are outside these figures.

The headless run measures generation and indexing up to one million nodes, selection analysis, staging a 10,000-way join, committing and undo. Use `--smoke --workflow` for a separate 1,000-way menu paint and join through the first updated map frame. Benchmark logs separate first draw, viewport completion, full-scene sampling and UI timer gaps. The GPU runs exercise dense geometry and a 1,600-edge polygon around the viewport. Unset `ATLASFORGE_BENCHMARK_OSM` to use synthetic data. Compare repeated runs on the same GPU and viewport.

### Verify bundled plugins against the packaged SDK

Build the Release app and [pack the SDK](#build-without-a-source-checkout) first. From the repository root run the following commands. The public build uses a separate output directory. Tags and Validation retain their optional references to the Presets project. The host API comes from NuGet.

```sh
dotnet msbuild tests/PublicPlugins.proj -m:1 -warnaserror
dotnet build tests/AtlasForge.Diagnostics -c Release -m:1 -warnaserror
```

From a writable scratch directory such as `bin/verify-ui`, run the following command on a desktop with a GPU. Only use DLLs you built and trust. This test explicitly approves the bundled DLLs from `bin/public-plugins` in a temporary profile.

```sh
dotnet ../diagnostics/Release/net10.0/AtlasForge.Diagnostics.dll --smoke --presets --detail --imports --sdk-plugins
```

Check the end of `results.txt` for the number of plugins that ran and stopped as imports. Omit `--sdk-plugins` to test the DLLs shipped with the app.

Run `dotnet ../diagnostics/Release/net10.0/AtlasForge.Diagnostics.dll --smoke --examples` from the same directory to load only [NodeHalo](tests/SdkExamples/NodeHalo/NodeHalo.cs), [CenterNode](tests/SdkExamples/CenterNode/CenterNode.cs) and [PixelGrid](tests/SdkExamples/PixelGrid/PixelGrid.cs). These examples reference the packaged SDK directly. The check verifies a selectable overlay, a single undoable edit and a grid drawn by a custom GL pass.

## Replace a built-in action

The [dependency planner](src/Desktop/Plugins/PluginPlan.cs) orders providers before consumers. It breaks ties using [bundled order](src/Desktop/Plugins/BundledPlugins.cs), then imported filename order. The last registration for a control or command ID wins. Input handlers with equal priority run in reverse plugin order.

For example, this replaces the World map action and keeps the user’s [World map shortcut](src/Desktop/Plugins/Bundled/Navigation/NavigationKeys.cs). It uses the Home action from the first example.

```csharp
plugin.WrapCommand("World", (editor, next, token) => editor.RunAsync("center.go", token));
```

The wrapper skips `next`, so only the Home action runs. Registering a new command with the same ID replaces the old binding too. Supply a shortcut with that command if you want it to have one.

## Share and troubleshoot

| Symptom | What to check |
| --- | --- |
| Import fails | Use the compiled entry DLL. Check the manifest, the one public entry class and its public parameterless constructor. A second copy with the same ID or assembly name conflicts even if the first is disabled. |
| Settings says **Blocked** | Read the dependency or ordering message. Check the SDK range, provider versions and selected capability provider. Break any required dependency cycle. |
| Settings says **Failed** | Read the exception shown under the plugin. Check the constructor, `Configure`, `Starting` and `InitializeAsync`. |
| Settings says **On next start** | Click Done and restart. If you started in safe mode, relaunch without `--safe-mode` to load imports. |
| An updated DLL will not import | Close AtlasForge, remove the old file from the local `plugins/` directory, then import the rebuilt file and approve it. Use [the app guide](README.md#plugins) for storage details. |
| An inspector control disappears | Return a fresh control each time the inspector is rebuilt. Drop old references in `InspectorClearing`. |
| A command exists but appears to do nothing | Use `await editor.RunAsync(id)` to detect failures. Check middleware and the owning plugin’s error message. `Run` only tells you whether the ID exists. |
| A service is missing | Check `editor.GetPluginState(id)`, the provider’s registered services in Settings and the exact type passed to `Service<T>`. |

`PluginHost.Args` contains the app's startup arguments. `PluginHost.Log(message)` writes diagnostics to the host trace. Smoke tests also append to `results.txt` in the working directory. Use `editor.Alert` for errors that require the user's attention.

- Use one managed DLL up to 32 MiB or an .afplugin package. Include one public, top-level class that implements `IAtlasPlugin` directly and has a public parameterless constructor. Declare plugin dependencies in the manifest and embed your own resources.
- For Git imports, put one compiled DLL or .afplugin package at the root of the default branch and share the HTTPS repository URL.
- If `Configure` throws, AtlasForge skips that plugin’s registrations. Check **Settings → Plugins** for the error. Handle exceptions in your own asynchronous code and Avalonia event handlers.
- Enabled plugins run with your account’s permissions. Only enable code you trust. Start AtlasForge with `--safe-mode` to skip imported plugins.
