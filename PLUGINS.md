# Writing AtlasForge plugins

A plugin is a .NET 10 class library. Reference the same AtlasForge source version as your target app. For a project in a sibling directory, save this as `CenterMap.csproj`.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../AtlasForge/AtlasForge.csproj" />
  </ItemGroup>
</Project>
```

Save this as `CenterMap.cs`.

```csharp
using AtlasForge;
using AtlasForge.Core;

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

## Try it

1. Run `dotnet build -c Release` in the plugin project.
2. In **Settings → Plugins**, choose **Choose DLL** and select `bin/Release/net10.0/CenterMap.dll`.
3. Enable **CenterMap**, click **Done**, then **Restart now**.
4. Click **Home** in the top bar. The map should move to Des Moines.

The build creates `AtlasForge.xml` beside `AtlasForge.dll`. Keep them together if you reference a compiled copy of AtlasForge. Your C# editor can then show help when you hover over a field or type a method call.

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
| `RemoveCommand(id)` | Remove an action and its shortcut. Remove its button separately. |
| `FeatureMenu(command, label, available, order, group)` | Show a registered command on right-click. Only the command ID and label are required. |
| `RemoveFeatureMenu(command)` | Hide the entry for a command ID. Its keyboard binding stays active. |
| `On(when, run)` | Call a function each time an editor event occurs. |
| `Gesture(action, gesture)` | Describe a mouse action for the Keybinds page. Use `Input` to implement it. |
| `Input(run)` | Receive editor key presses and map pointer events. Set `args.Handled = true` only when you handle the event. |

IDs are case-sensitive. The example uses `center.button` for the control and `center.go` for its action. You can give several buttons the same action. Use `editor.HasCommand(id)` to check for an action and `editor.Run(id)` to call it. A true result means the command was found. It may still be running.

### Feature menu

The Editing plugin selects the clicked node or way before calling `editor.OpenFeatureMenu()`. Right-clicking a member of a group preserves the group. Menu entries use the current command and its active map shortcuts, including any alternates. Missing commands are skipped. Entries with the same command ID replace earlier ones. Lower orders appear first, with 100 as the default. Supply a shared group name for a submenu.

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

Availability callbacks run on every menu opening. Keep them quick and free of side effects. Check preconditions inside the command too, since keyboard activation bypasses the menu. The built-in editing commands use the field names in [Keybinds.cs](src/Desktop/UI/Keybinds.cs) as IDs. Use `editing.insert` for the pointer-based Insert vertex command.

### Where controls appear

Use a [Ui](src/Desktop/UI/Design.cs) helper or return an Avalonia control. Each control can have only one parent. Smaller `order` values come first. The default is 100. For `icon`, use a [bundled icon](assets/icons) name without the file extension, such as `home`.

| UiSlot | Location |
| --- | --- |
| `HeaderLeft` | Next to the logo and file buttons |
| `HeaderRight` | Near View and Settings |
| `Tools` | Tool strip above the map, hidden in overview mode |
| `Map` | On top of the map. Set alignment and margins to position it. |
| `ViewMenu` | A section in the View menu |
| `Inspector` | Details for the selected feature. The editor rebuilds this control when selection changes. |
| `InspectorActions` | Buttons below the details. Read the selection when the button is clicked. |
| `Attribution` | Below the OpenStreetMap credit |
| `Status` | Right side of the bottom bar |
| `Settings` | A settings page. Use `plugin.Settings(...)` for this slot. |

For example, put this inside `Configure` to show the selected feature’s name in the inspector.

```csharp
plugin.Add("center.name", UiSlot.Inspector, editor =>
{
    var feature = editor.Selected is { } key ? editor.Doc.Find(key) : null;
    return Ui.Note(feature?.Title ?? "No feature selected");
});
```

Use `Ui.Toggle(title, value, update)` for a checkbox. The callback receives the new value. Your plugin decides how to save it. For a group of choices, `ViewChoices<T>` provides labeled rows, selection and filtering. Read `Selected` for the current ID and listen to `Changed` for updates. See [ImageryPlugin](src/Desktop/Plugins/Bundled/Imagery/ImageryPlugin.cs) for a complete example.

Use `editor.CommandButton(title, icon, shortcut)` to make a button that runs the current action for a shortcut ID. Its tooltip follows the shortcut. Call `editor.OpenSettings(pageId)` to show a specific page. The ID is the first argument to `plugin.Settings`.

### When callbacks run

| EditorEvent | What you can do |
| --- | --- |
| `Starting` | Set up the map before AtlasForge builds the layout. |
| `Ready` | Change the finished window layout or inspect `SettingsContent`. |
| `Opened` | Use the initial camera position. Map data may still be loading. |
| `ViewChanged` | Reposition an overlay after a pan, zoom or resize. Keep this fast. |
| `DocumentReplaced` | Drop references to the old document. The selection may still be changing. |
| `DocumentSaved` | Refresh after a successful full save changes the comparison baseline. |
| `DocumentChanged` | Read updated data after edits, undo, redo or downloads. |
| `SelectionChanged` | Read `Selected`, which can be null. |
| `ToolChanged` | Read `Mode` after the editor sets a tool. |
| `PointerCaptureLost` | Clear any drag in progress, even if the pointer left the window. |
| `InspectorClearing` | Release references to controls that are about to leave the inspector. |
| `OverviewChanged` | Check `Camera.Overview` to switch between overview and editing controls. |
| `Closed` | Stop timers, cancel work and release resources. |

## Work with the editor

Use the [Editor](src/Desktop/UI/Editor.cs) passed to your callback. It is an Avalonia window. Keep UI changes on the UI thread.

| Member | Meaning |
| --- | --- |
| `Doc` | Current map data and edit history. Read it again after a document change. |
| `Selected` | Last selected feature key, or null. Call `Select(key)` to select one or `Select(null)` to clear it. |
| `Selection` | All highlighted keys in selection order. Call `SelectMany(keys)` to replace them. The last key drives the inspector. |
| `Mode` | Current tool. `SetMode` changes tools and clears the selection and unfinished drawing. |
| `Draft` | Nodes in the unfinished drawing, in click order. Some may be new. |
| `Hover` | Shape under the pointer or snap target, if any. |
| `Mouse` | Pointer position on the map surface. Convert it with `editor.Camera.World(editor.Mouse)`. |
| `Drag` | Node being dragged, or null. |
| `DragAt` | Preview position of that node in map coordinates. Only use it while `Drag` has a value. |
| `Camera` | Map center, size and zoom. Call `View()` after moving it. Use `View(false)` for a temporary view. |
| `Map` | Map renderer. A custom `BuildMesh` function runs on multiple worker threads. Keep UI work out of it. |
| `SidePanel` | Set a control to replace the inspector in the resizable right sidebar. Apply pending edits before opening. Set null to restore the inspector. |
| `Surface` | Overlay that receives pointer events. Use `args.GetPosition(editor.Surface)` for a pointer event. |
| `OverviewTiles` | Overview tile manager. `Ready` counts loaded tiles and `Total` counts visible tiles. |
| `Downloads` | OSM data loader. Read `Downloads.Live` and `Downloads.Error` when `Downloads.LiveChanged` fires. Unsubscribe in `Closed`. |
| `PressPosition` | Where the current press began on the map. Subtract this from `Mouse` to measure a drag. |
| `HasDragged` | True after the pointer travels beyond the editor’s click threshold. |
| `OverviewEnabled` | Allow overview tiles at low zoom. The live plugin enables this. |
| `ViewButton` | Button that opens the View menu. A layer can highlight it when active. |
| `DocumentName` | Name shown in the title bar. |
| `Gestures` | Action names and mouse gestures supplied by active plugins. |
| `HasPendingEdits` | True when a plugin has unsaved input outside the document. |
| `IsLocal` | Whether the editor treats the current map as local data. |
| `IsBusy` | A file operation is running. Wait before editing. |
| `Unsaved` | Edits, pending tags or an unfinished drawing need attention before you replace the document. |
| `Commands` | IDs of the actions registered in this window. |
| `SettingsContent` | Shared settings panel. Call `OpenSettings()` to show it. |

Use `editor.Commit(items, focus, delete)` to make one undoable edit. Pass the new or changed features in `items`. Set `focus` to the key to select afterward, or null to clear selection. The optional `delete` argument removes one unreferenced feature.

Use `editor.Doc.Revert(keys)` to restore the saved versions of specific unsaved objects in one undoable step. Include edited vertices explicitly to restore their positions and tags. The document restores missing dependencies deleted since the last save and adjusts parent ways when removing inserted vertices. An unsafe removal throws `InvalidOperationException` before anything changes. Call `editor.RefreshDocument()` and refresh the selection with surviving keys afterward.

For multiple removals, call `editor.Doc.CommitBatch(updates, deletions)` with each affected feature once. Include the updated parents of any deleted node or way. AtlasForge rejects dangling references before modifying the document. Follow the batch with `editor.RefreshDocument()` and `editor.SelectMany(keys)` to refresh the map and selection.

`editor.Replace(doc, name, download)` replaces the entire document without asking to save. Check `Unsaved` first. Use a short display name and set `download` to false for local files.

### Share work between plugins

Use `editor.FindPlugin<T>()` to find an active plugin by an interface both plugins know. It returns the last match or null. Look up optional plugins in `Starting` or later, after registration. For example, the tag inspector can edit raw tags even when the preset provider is off.

A form with unfinished edits can implement `IEditBuffer`. Return true from `HasPendingEdits` while the form contains changes. In `ApplyEdits()`, validate the input and write it to the document. Return false if the user needs to correct something. The editor includes pending edits in `Unsaved`. Before saving or switching selections, call `editor.ApplyPendingEdits()` and stop if it returns false.

- Use `RefreshDocument()` after changing `Doc` directly when you need to keep the current input and caret. Use `RefreshInspector()` to rebuild the selection panel and discard its current controls.
- Use `MergeAsync(items, token)` for incoming map data. The editor merges small batches and refreshes the map. Call it on the UI thread.
- Use `RunBusy(operation)` for a file task that must finish before the window can close. If another task is busy, the new task is skipped. Capture `var changes = editor.Doc.UnsavedChanges.ToArray()` alongside the full snapshot before writing it. Call `editor.MarkSaved(changes, name)` only after a successful full save. `UnsavedChanges` contains one `Edit` per changed object, with null `Before` for additions and null `After` for deletions. `Doc.Changes` counts pending export actions separately.
- Use `await editor.MayDiscard()` before replacing a document. For a custom confirmation, `await editor.Ask(title, message, ok, cancel)` returns true only when the user confirms. Use `await editor.Alert(title, message)` for an error with a single OK button.

## Draw on the GPU

Only enable plugins you trust. They run inside AtlasForge with access to your files and the graphics driver. A slow shader can freeze the display or trigger GPU recovery. Start with `--safe-mode` to skip imported plugins if the app stops opening.

This plugin draws a translucent orange triangle over the map. Use the same project file as the first example. Put shader text inside the DLL as strings or embedded resources so it travels with the plugin.

```csharp
using AtlasForge;
using AtlasForge.Rendering;
using Silk.NET.OpenGLES;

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

### Choose what to change

| Pass and shader ID | Order | What it draws |
| --- | ---: | --- |
| [imagery](src/Desktop/Plugins/Bundled/Imagery/ImageryPass.cs) | 100 | Satellite tiles |
| [fill](src/Desktop/Plugins/Bundled/VectorMap/FillPass.cs) | 200 | Polygon interiors |
| [line](src/Desktop/Plugins/Bundled/VectorMap/StrokePass.cs) | 300 | Roads, outlines and nodes |

- **Change colors or vertex positions** with `p.Shader(id, vertex, fragment)`. Use an existing shader ID and preserve the attributes and uniforms its pass supplies. See the [vector](src/Desktop/Plugins/Bundled/VectorMap/Shaders) and [imagery](src/Desktop/Plugins/Bundled/Imagery/Shaders) stages. Omit `#version`. AtlasForge supplies GLSL 330 core or ES 300.
- **Insert a layer** with `p.RenderPass(id, order, create, ...shaderIds)`. Use a new ID and order 250 to draw over polygons and under roads. Declare every program you use. A pass can use several programs or none. Only programs requested by active passes are linked.
- **Replace a pass** by registering its ID with your own factory. Use `p.RemoveRenderPass("line")` to hide strokes entirely. Shader IDs and pass IDs are independent. The last registration for each ID wins.
- **Replace all map drawing** by removing all three passes and adding your own. You can clear the framebuffer yourself, draw offscreen and run multiple passes. Avalonia controls, labels and overview tiles sit above the GL surface. Set `editor.OverviewEnabled = false` in `Starting` if you provide your own world map.

### Use the context safely

`Draw` receives the current camera and meshes through `frame.Map`. The framebuffer and viewport are ready. Width and height are physical pixels. Camera coordinates use logical pixels. Each pass gets a private vertex array and premultiplied alpha blending. Restore any extra state you change, including pixel storage, texture units, samplers and buffer bindings. The context is shared.

Create buffers and textures in `Draw` when you first need them. Delete them in `Release(GL gl)`. If the context disappears, `ContextLost()` runs instead. Drop references there without calling GL. The factory creates a fresh instance when rendering resumes. Never dispose the host GL object, programs or vertex array. A thrown draw exception stops that pass for the rest of the context.

Look up programs and uniform locations each frame. In Debug, pass a directory as the fourth argument to `Shader` to watch `<id>.vert` and `<id>.frag`. A bad live edit keeps the last good programs. On startup, a failed override falls back to an earlier definition when available. A missing program skips only passes that require it. Check **Settings → Plugins** for startup errors.

### What the bundled plugins own

The editor supplies the window, map surface, document, selection, settings shell and event routing. Each plugin below has one instance per window. A disabled plugin creates no controls and registers no callbacks.

| Plugin | Responsibilities |
| --- | --- |
| [Files](src/Desktop/Plugins/Bundled/Files/FilesPlugin.cs) | File pickers, startup file, OSM read, save and export |
| [Changes](src/Desktop/Plugins/Bundled/Changes/ChangesPlugin.cs) | `changes.review` status button, right panel and `changes.overlay` map diff |
| [Live](src/Desktop/Plugins/Bundled/Live/LivePlugin.cs) | Download switch, tile requests and editable data requests |
| [Navigation](src/Desktop/Plugins/Bundled/Navigation/NavigationPlugin.cs) | Pan, zoom, world view and overview gestures |
| [Editing](src/Desktop/Plugins/Bundled/Editing/EditingPlugin.cs) | Drawing, snapping, dragging, deletion, undo and redo |
| [Tags](src/Desktop/Plugins/Bundled/Tags/TagsPlugin.cs) | Tag form, validation, connected ways and pending edits |
| [Presets](src/Desktop/Plugins/Bundled/Presets/PresetsPlugin.cs) | Catalog, preset picker, updates and notifications to the tag form |
| [Vector map](src/Desktop/Plugins/Bundled/VectorMap/VectorMapPlugin.cs) | Polygon and stroke shaders, visible chunks, vertex buffers and draw calls |
| [Display](src/Desktop/Plugins/Bundled/Display/DisplayPlugin.cs) | Label and node visibility |
| [Imagery](src/Desktop/Plugins/Bundled/Imagery/ImageryPlugin.cs) | Satellite textures, shaders, alignment, controls, credits and cleanup |
| [Shortcuts](src/Desktop/Plugins/Bundled/Shortcuts/ShortcutsPlugin.cs) | Shortcut preferences, key editor and gesture list |

## Replace a built-in action

The [built-in plugins](src/Desktop/Plugins/Bundled) load in [registration order](src/Desktop/Plugins/BundledPlugins.cs). Imported plugins follow in filename order. The last registration for a control or command ID wins. Input handlers run in reverse plugin order.

For example, this replaces the World map action and keeps the user’s [World map shortcut](src/Desktop/UI/Keybinds.cs). It uses the Home action from the first example.

```csharp
plugin.Command(Keybinds.World, editor => editor.Run("center.go"));
```

For a new shortcut, give it a unique ID and choose a `ShortcutScope`. Use `Editing` for the editing map, `Overview` for the overview or `Map` for both. `Editor` also covers text fields, where normal typing takes priority. Separate dialogs handle their own shortcuts. Custom shortcuts do not appear in the built-in keybind list.

## Share and troubleshoot

- Use one managed DLL up to 32 MiB. Include one public, top-level class that implements `IAtlasPlugin` directly and has a public parameterless constructor. Use dependencies supplied by AtlasForge or embed your resources.
- For Git imports, put the compiled DLL at the root of the default branch and share the HTTPS repository URL.
- If `Configure` throws, AtlasForge skips that plugin’s registrations. Check **Settings → Plugins** for the error. Handle exceptions in your own asynchronous code and Avalonia event handlers.
- Enabled plugins run with your account’s permissions. Only enable code you trust. Start AtlasForge with `--safe-mode` to skip imported plugins.
