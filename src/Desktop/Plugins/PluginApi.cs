using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AtlasForge;

/// <summary>Implement this interface on one public class with a public, parameterless constructor.</summary>
public interface IAtlasPlugin
{
    /// <summary>Runs once per editor window. Register what your plugin adds here.</summary>
    /// <param name="plugin">Use this builder during Configure. Your callbacks receive the editor later.</param>
    void Configure(PluginBuilder plugin);
}

/// <summary>Where AtlasForge places a control. Use a separate control for each slot.</summary>
public enum UiSlot
{
    /// <summary>Top bar next to the AtlasForge logo and file buttons.</summary>
    HeaderLeft,

    /// <summary>Top bar near View and Settings.</summary>
    HeaderRight,

    /// <summary>Tool strip at the top of the map. Hidden in overview mode.</summary>
    Tools,

    /// <summary>Overlay above the map. Set alignment and margins to position the control.</summary>
    Map,

    /// <summary>Section in the View menu. The menu adds a divider between sections.</summary>
    ViewMenu,

    /// <summary>Details for the selected feature. Read Editor.Selected each time you build the control.</summary>
    Inspector,

    /// <summary>Buttons at the bottom of the inspector. Read Editor.Selected when clicked.</summary>
    InspectorActions,

    /// <summary>Credit line below the OpenStreetMap credit in the lower right corner.</summary>
    Attribution,

    /// <summary>Right side of the bottom bar, after the map statistics.</summary>
    Status,

    /// <summary>A page in the Settings dialog. Register it with PluginBuilder.Settings.</summary>
    Settings,
}

/// <summary>Points in the life of an editor window when your plugin can run code.</summary>
public enum EditorEvent
{
    /// <summary>The map exists. Set up rendering here before AtlasForge builds the window layout.</summary>
    Starting,

    /// <summary>The window layout and settings pages are ready. You can now change their appearance.</summary>
    Ready,

    /// <summary>The window has opened and the camera has its initial position. Data may still be loading.</summary>
    Opened,

    /// <summary>The camera or map size was refreshed. This can run many times while panning.</summary>
    ViewChanged,

    /// <summary>Editor.Doc now points to a new document. The old selection may still be present.</summary>
    DocumentReplaced,

    /// <summary>An edit, undo, redo or download updated the current document. Read Editor.Doc for the result.</summary>
    DocumentChanged,

    /// <summary>A full save updated the baseline for unsaved changes.</summary>
    DocumentSaved,

    /// <summary>The editor refreshed its selection. Editor.Selected is null when nothing is selected.</summary>
    SelectionChanged,

    /// <summary>The editor set the current tool and cleared the drawing. Read Editor.Mode for the tool.</summary>
    ToolChanged,

    /// <summary>The editor window closed. Stop timers, cancel background work and release resources here.</summary>
    Closed,

    /// <summary>Release any state held for a map drag when the pointer loses capture.</summary>
    PointerCaptureLost,

    /// <summary>The inspector is about to replace its controls. Drop references to the old form.</summary>
    InspectorClearing,

    /// <summary>The camera switched between the tile overview and editable map.</summary>
    OverviewChanged,
}

/// <summary>Implement this on a plugin that holds edits outside the document, such as an open form.</summary>
public interface IEditBuffer
{
    /// <summary>True when closing the window would lose work.</summary>
    bool HasPendingEdits { get; }

    /// <summary>Apply pending edits. Return false to stop the action if the user needs to correct a field.</summary>
    bool ApplyEdits();
}

/// <summary>Registers controls, commands and callbacks for this plugin. Give each new item a unique ID.</summary>
public sealed class PluginBuilder
{
    readonly Action<Exception> failed;

    internal PluginBuilder(string id, string dataDirectory, Action<Exception> failed)
    {
        this.failed = failed;
        Id = id;
        DataDirectory = dataDirectory;
    }

    /// <summary>The plugin identifier. Prefix your control and command IDs with this value to avoid clashes.</summary>
    public string Id { get; }

    /// <summary>Folder for this plugin’s files. Call Directory.CreateDirectory(DataDirectory) before writing.</summary>
    public string DataDirectory { get; }
    internal readonly Dictionary<string, ShaderSource> Shaders = new();
    internal readonly Dictionary<string, RenderStep?> Passes = new();

    /// <summary>Supply a program for any pass. A later plugin can replace both stages using the same ID.</summary>
    /// <param name="id">Shared program name, such as "line". Use a unique prefix for new programs.</param>
    /// <param name="vertex">GLSL that positions vertices. The host adds the version and precision header.</param>
    /// <param name="fragment">GLSL that colors pixels. Output premultiplied alpha for the default blend mode.</param>
    /// <param name="debugDirectory">Optional folder containing id.vert and id.frag for live edits in Debug builds.</param>
    public void Shader(string id, string vertex, string fragment, string? debugDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(vertex);
        ArgumentException.ThrowIfNullOrWhiteSpace(fragment);
        Shaders[id] = new(vertex, fragment, debugDirectory, failed);
    }

    /// <summary>Add a drawing step or replace the step with this ID. The host manages programs and a private vertex array.</summary>
    /// <param name="id">Shared step name. Use "imagery", "fill" or "line" to replace a bundled pass.</param>
    /// <param name="order">Smaller values draw first. Imagery uses 100, fills 200 and strokes 300.</param>
    /// <param name="create">Return a fresh pass each time the graphics context starts. Allocate GPU objects in Draw.</param>
    /// <param name="shaders">Program IDs this step needs. The host skips the step if any are unavailable.</param>
    public void RenderPass(string id, int order, Func<IRenderPass> create, params string[] shaders)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(create);
        ArgumentNullException.ThrowIfNull(shaders);
        foreach (var shader in shaders)
            ArgumentException.ThrowIfNullOrWhiteSpace(shader);
        Passes[id] = new(order, create, [.. shaders], failed);
    }

    /// <summary>Remove an earlier drawing step by ID. Other passes may still use its shaders.</summary>
    public void RemoveRenderPass(string id) => Passes[id] = null;

    internal readonly Dictionary<string, Contribution?> Controls = new();
    internal readonly Dictionary<string, EditorCommand?> Commands = new();
    internal readonly Dictionary<string, FeatureAction?> FeatureActions = new();

    /// <summary>Show a command in the map's feature menu. The menu reads its current shortcut on opening.</summary>
    /// <param name="command">Registered command ID. Reuse an ID to replace its menu entry.</param>
    /// <param name="label">Text shown beside the shortcut.</param>
    /// <param name="available">Return true for supported selections. Do not change the document here.</param>
    /// <param name="order">Lower numbers appear first.</param>
    /// <param name="group">Optional submenu title. Leave empty for the main menu.</param>
    public void FeatureMenu(
        string command,
        string label,
        Func<Editor, bool>? available = null,
        int order = 100,
        string group = ""
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        FeatureActions[command] = new(label, available, order, group);
    }

    /// <summary>Hide a command from the feature menu without removing its shortcut.</summary>
    public void RemoveFeatureMenu(string command) => FeatureActions[command] = null;

    internal readonly List<(EditorEvent Event, Action<Editor> Run)> Events = new();
    internal readonly List<(string Action, string Gesture)> Gestures = new();

    /// <summary>Describe a mouse gesture for plugins that display input help.</summary>
    public void Gesture(string action, string gesture) => Gestures.Add((action, gesture));

    internal readonly List<Action<Editor, RoutedEventArgs>> Inputs = new();

    /// <summary>Adds a control. Reuse a control or page ID to replace it.</summary>
    /// <param name="id">A case-sensitive name such as center.button.</param>
    /// <param name="slot">Where the control appears. Use Settings for a settings page.</param>
    /// <param name="build">Return a new control with no parent. The inspector calls this again when selection changes.</param>
    /// <param name="order">Lower numbers appear first within the slot. The default is 100.</param>
    public void Add(string id, UiSlot slot, Func<Editor, Control> build, int order = 100)
    {
        if (slot == UiSlot.Settings)
            throw new ArgumentException("Use Settings to supply a page title.");
        Controls[id] = new(slot, build, order);
    }

    /// <summary>Adds a page to the Settings dialog. The editor reuses the page when Settings reopens.</summary>
    /// <param name="id">A unique control ID, or an existing page ID to replace.</param>
    /// <param name="title">Page name shown in the sidebar and above the content.</param>
    /// <param name="build">Return a new control for the page body. AtlasForge supplies the title and scrolling.</param>
    /// <param name="order">Lower numbers appear first. The plugin manager always comes last.</param>
    /// <param name="icon">Name of an icon in assets/icons without the .svg extension. Defaults to settings.</param>
    public void Settings(
        string id,
        string title,
        Func<Editor, Control> build,
        int order = 100,
        string icon = "settings"
    ) => Controls[id] = new(UiSlot.Settings, build, order, title, icon, id);

    /// <summary>Removes a control or settings page. Its commands stay available.</summary>
    /// <param name="id">Exact ID used in Add or Settings.</param>
    public void Remove(string id) => Controls[id] = null;

    /// <summary>Registers an action for Editor.Run. Reusing an ID replaces the action and its shortcut.</summary>
    /// <param name="id">Case-sensitive command name, for example center.go.</param>
    /// <param name="run">Action to run on the UI thread with the current editor.</param>
    /// <param name="shortcut">Optional key binding. Leave it out to run the command only by ID.</param>
    public void Command(string id, Action<Editor> run, Shortcut? shortcut = null) =>
        Commands[id] = new(run, shortcut);

    /// <summary>Registers an action under the shortcut’s ID.</summary>
    /// <param name="shortcut">Pass a built-in shortcut such as Keybinds.World to keep the user’s key choices.</param>
    /// <param name="run">Action to run when the key matches or the editor runs this ID.</param>
    public void Command(Shortcut shortcut, Action<Editor> run) => Command(shortcut.Id, run, shortcut);

    /// <summary>Removes a command and its shortcut. Remove its button separately if needed.</summary>
    /// <param name="id">Exact command ID, for example Keybinds.World.Id.</param>
    public void RemoveCommand(string id) => Commands[id] = null;

    /// <summary>Runs a callback whenever the chosen event occurs. Plugins run in registration order.</summary>
    /// <param name="when">The event to listen for.</param>
    /// <param name="run">Receives the editor on the UI thread. Keep frequent callbacks short.</param>
    public void On(EditorEvent when, Action<Editor> run) => Events.Add((when, run));

    /// <summary>Handles map pointer events and editor key presses. The last plugin registered runs first.</summary>
    /// <param name="run">Check the event type before using it. Set Handled to true to stop further plugin input handlers.</param>
    public void Input(Action<Editor, RoutedEventArgs> run) => Inputs.Add(run);
}

internal record FeatureAction(string Label, Func<Editor, bool>? Available, int Order, string Group);

internal record Contribution(
    UiSlot Slot,
    Func<Editor, Control> Build,
    int Order,
    string Title = "",
    string Icon = "",
    string PageId = ""
);

internal record EditorCommand(Action<Editor> Run, Shortcut? Shortcut);
