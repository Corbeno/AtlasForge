using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AtlasForge;

/// <summary>Implement this interface on one public class with a public, parameterless constructor.</summary>
public interface IAtlasPlugin
{
    /// <summary>Register commands, services and controls here. Configure runs once per window and also for command-line plugins. Use Starting for code that needs the editor.</summary>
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

    /// <summary>Toolbar visible only when overview tiles are active.</summary>
    OverviewTools,

    /// <summary>Overlay above the map. Set alignment and margins to position the control.</summary>
    Map,

    /// <summary>Section in the View menu. The menu adds a divider between sections.</summary>
    ViewMenu,

    /// <summary>Details for the selected feature. Read Editor.Selected each time you build the control.</summary>
    Inspector,

    /// <summary>Footer controls dock left by default. Use DockPanel.SetDock for right alignment. Read Editor.Selected when clicked.</summary>
    InspectorActions,

    /// <summary>A full sidebar panel. Use Panel to supply a visibility rule.</summary>
    Sidebar,

    /// <summary>Credit line below the OpenStreetMap credit in the lower right corner.</summary>
    Attribution,

    /// <summary>Right side of the bottom bar, ordered with other indicators.</summary>
    Status,

    /// <summary>A page in the Settings dialog. Register it with PluginBuilder.Settings.</summary>
    Settings,

    /// <summary>Left side of the bottom bar, before background jobs and right-aligned indicators.</summary>
    StatusLeft,
}

/// <summary>Points in the life of an editor window when your plugin can run code.</summary>
public enum EditorEvent
{
    /// <summary>The map exists. Set up rendering here before AtlasForge builds the window layout.</summary>
    Starting,

    /// <summary>Choose the initial camera before the first view refresh.</summary>
    Opening,

    /// <summary>The user changed the camera and requested persistence.</summary>
    RememberView,

    /// <summary>Flush pending preferences before restarting.</summary>
    Restarting,

    /// <summary>Periodic UI refresh while the editor is open.</summary>
    Tick,

    /// <summary>The window layout and settings pages are ready. You can now change their appearance.</summary>
    Ready,

    /// <summary>The window has opened and the camera has its initial position. Data may still be loading.</summary>
    Opened,

    /// <summary>The camera or map size was refreshed. This can run many times while panning.</summary>
    ViewChanged,

    /// <summary>Editor.Doc now points to a new document. The old selection may still be present.</summary>
    DocumentReplaced,

    /// <summary>The editor refreshed map data. Read Editor.Doc for the current state or use OnDocumentChanged for the exact edits.</summary>
    DocumentChanged,

    /// <summary>A full save updated the baseline for unsaved changes.</summary>
    DocumentSaved,

    /// <summary>The editor refreshed its selection. Editor.Selected is null when nothing is selected.</summary>
    SelectionChanged,

    /// <summary>The active tool changed. Read Editor.ActiveTool for its ID.</summary>
    ToolChanged,

    /// <summary>A temporary command, overlay or control was added or removed.</summary>
    ContributionsChanged,

    /// <summary>A different data or tile source was selected for this window.</summary>
    SourceChanged,

    /// <summary>Stop timers and unsubscribe from events. Runs on close and during cleanup if startup failed.</summary>
    Closed,

    /// <summary>Release any state held for a map drag when the pointer loses capture.</summary>
    PointerCaptureLost,

    /// <summary>The inspector is about to replace its controls. Drop references to the old form.</summary>
    InspectorClearing,

    /// <summary>The camera switched between the tile overview and editable map.</summary>
    OverviewChanged,

    /// <summary>After entering a task or returning to Standard.</summary>
    ModeChanged,
}

/// <summary>Implement this on a plugin that holds edits outside the document, such as an open form.</summary>
public interface IEditBuffer
{
    /// <summary>True while your plugin holds input that the document does not yet contain. Leave the input alone during this check.</summary>
    bool HasPendingEdits { get; }

    /// <summary>Apply pending edits. Return false to stop the action if the user needs to correct a field.</summary>
    bool ApplyEdits();
}

/// <summary>Progress of a plugin in this editor window.</summary>
public enum PluginState
{
    /// <summary>Installed but not configured, including disabled plugins.</summary>
    Discovered,

    /// <summary>Registrations were published.</summary>
    Configured,

    /// <summary>Starting or asynchronous setup is running.</summary>
    Initializing,

    /// <summary>Startup succeeded. This can precede the window's Ready event.</summary>
    Ready,

    /// <summary>Cleanup is in progress.</summary>
    Stopping,

    /// <summary>Cleanup finished.</summary>
    Stopped,

    /// <summary>Planning, configuration or initialization failed.</summary>
    Failed,
}

/// <summary>Optional window lifecycle. Initialize after Starting and release resources in reverse dependency order.</summary>
public interface IPluginLifecycle
{
    /// <summary>Complete startup before the host builds controls.</summary>
    /// <param name="editor">Current window. Wait for Ready before using the full layout.</param>
    /// <param name="token">Observe cancellation while preparing resources.</param>
    /// <remarks>The host waits for this task before initializing required consumers. Throw to stop startup for this plugin and those consumers.</remarks>
    Task InitializeAsync(Editor editor, CancellationToken token);

    /// <summary>Release resources before providers stop. Also called after partial initialization.</summary>
    /// <param name="token">Requests cancellation after ten seconds. Return promptly even if initialization failed.</param>
    /// <remarks>Closed runs first. Release resources you own before your providers shut down.</remarks>
    Task ShutdownAsync(CancellationToken token);
}

/// <summary>Intercept a command. Await next once to continue or return without calling it to suppress execution.</summary>
/// <param name="editor">Window that issued the command.</param>
/// <param name="next">Await this once to run the next wrapper or command. Calling the same command by ID here starts the chain again.</param>
/// <param name="token">Check before applying changes after a wait.</param>
public delegate Task CommandMiddleware(Editor editor, Func<Task> next, CancellationToken token);

/// <summary>Registers controls, commands and callbacks for this plugin. Give each new item a unique ID.</summary>
public sealed partial class PluginBuilder
{
    internal readonly Dictionary<
        string,
        (
            int Order,
            Action<Editor, Avalonia.Media.DrawingContext> Draw,
            Func<Editor, Avalonia.Point, Key?>? Pick
        )?
    > Overlays = new();

    /// <summary>Draw above the GPU map in logical pixels. Lower orders draw first. Call Surface.InvalidateVisual after state changes.</summary>
    /// <param name="id">Stable overlay name. Reuse an ID to replace an earlier layer.</param>
    /// <param name="order">For example, 350 draws between the selection and draft overlays.</param>
    /// <param name="draw">Use the current editor and drawing context only during this callback.</param>
    /// <param name="pick">Return a visible feature key at a surface point in logical pixels, or null to defer.</param>
    public void Overlay(
        string id,
        int order,
        Action<Editor, Avalonia.Media.DrawingContext> draw,
        Func<Editor, Avalonia.Point, Key?>? pick = null
    ) => Overlays[id] = (order, draw, pick);

    /// <summary>Remove an earlier overlay by ID.</summary>
    public void RemoveOverlay(string id) => Overlays[id] = null;

    readonly Action<Exception> failed;

    /// <summary>Read an embedded shader stage by file name.</summary>
    internal static string Stage(System.Reflection.Assembly assembly, string file)
    {
        using var stream = assembly.GetManifestResourceStream("AtlasForge.Shaders." + file)
            ?? throw new InvalidDataException($"Missing shader {file}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Load a vertex and fragment shader from the calling plugin.</summary>
    /// <param name="assembly">Assembly containing the shaders, usually GetType().Assembly.</param>
    /// <param name="id">Shared name for the resources AtlasForge.Shaders.id.vert and AtlasForge.Shaders.id.frag.</param>
    /// <param name="path">Leave this out. Debug builds use the calling file to locate the adjacent Shaders folder.</param>
    public void EmbeddedShader(
        System.Reflection.Assembly assembly,
        string id,
        [System.Runtime.CompilerServices.CallerFilePath] string path = ""
    )
    {
        string? directory = null;
#if DEBUG
        directory = Path.Combine(Path.GetDirectoryName(path)!, "Shaders");
#endif
        Shader(id, Stage(assembly, id + ".vert"), Stage(assembly, id + ".frag"), directory);
    }

    internal readonly Dictionary<Type, object> Services = new();

    /// <summary>Publish a window-scoped instance under a shared public contract.</summary>
    /// <typeparam name="T">Contract that consumers request. Specify the interface explicitly when publishing an implementation.</typeparam>
    /// <param name="service">Instance for this window. Registering the same type twice in one plugin keeps the last value.</param>
    public void Service<T>(T service)
        where T : class => Services[typeof(T)] = service ?? throw new ArgumentNullException(nameof(service));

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
    internal Func<string, Stream?>? AssetReader { get; init; }

    /// <summary>Open a read-only stream under the package assets directory, or null if missing. Dispose after reading.</summary>
    /// <param name="path">Path relative to assets/, for example styles/roads.json. Use forward slashes.</param>
    /// <returns>A new stream to dispose after reading, or null for an absent asset or standalone DLL.</returns>
    public Stream? OpenAsset(string path) => AssetReader?.Invoke("assets/" + path);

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
    /// <param name="id">Exact pass ID, for example fill. This has no effect on later registrations.</param>
    public void RemoveRenderPass(string id) => Passes[id] = null;

    /// <summary>Supply editable data. The last registration wins. Use Closed to release resources.</summary>
    public void DataSource(IDataSource source) => Service<IDataSource>(source);

    /// <summary>Supply the overview map and its zoom policy.</summary>
    public void TileSource(ITileSource source) => Service<ITileSource>(source);

    internal readonly Dictionary<string, (int Order, Func<Shape, FeatureStyle, FeatureStyle> Apply)?> Styles =
        new();

    /// <summary>Transform the current style on a mesh worker. Higher orders run later. Return the incoming style for unrelated shapes.</summary>
    /// <param name="id">Stable rule name. Reuse an ID to replace an earlier rule.</param>
    /// <param name="order">VectorMap applies its defaults at zero. Use a larger number to customize them.</param>
    /// <param name="apply">Receives the shape and the result of previous rules. Keep UI access out of this callback.</param>
    public void MapStyle(string id, int order, Func<Shape, FeatureStyle, FeatureStyle> apply) =>
        Styles[id] = (order, apply);

    /// <summary>Remove an earlier style rule by ID.</summary>
    public void RemoveMapStyle(string id) => Styles[id] = null;

    internal readonly Dictionary<string, UiIcon> Icons = new();

    /// <summary>Register a single-path SVG from a readable stream and return a handle for standard controls. You own the stream.</summary>
    public UiIcon Icon(string id, Stream svg)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var icon = new UiIcon(id, IconAssets.ReadPath(svg));
        Icons.Add(id, icon);
        return icon;
    }

    /// <summary>Register an embedded SVG resource from a plugin assembly. The resource name includes the extension.</summary>
    public UiIcon Icon(string id, System.Reflection.Assembly assembly, string resource)
    {
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new FileNotFoundException(resource);
        return Icon(id, stream);
    }

    internal readonly Dictionary<string, ToolOptions> Options = new();
    internal string? DefaultTool;
    internal readonly Dictionary<string, IEditorTool> Tools = new();
    internal readonly List<Action<Editor, DocumentChange>> Changes = new();

    /// <summary>Register a primary map tool for this window. Use Editor.ActivateTool to select it.</summary>
    /// <param name="id">Unique ID for Editor.ActivateTool, such as plugin.Id + ".inspect".</param>
    /// <param name="tool">Instance to receive input while selected. Register a button or command separately to activate it.</param>
    /// <param name="isDefault">Activate this tool at startup and after FinishTool. The last default wins.</param>
    /// <param name="options">Where the tool works and what happens to selection on entry.</param>
    public void Tool(string id, IEditorTool tool, bool isDefault = false, ToolOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Options[id] = options ?? new();
        Tools[id] = tool ?? throw new ArgumentNullException(nameof(tool));
        if (isDefault)
            DefaultTool = id;
    }

    /// <summary>Observe each committed batch, including history and downloads, before the UI refresh.</summary>
    /// <param name="run">Read the batch from the second argument. Queue further edits until this callback returns.</param>
    /// <remarks>The editor follows document replacements for you. Use EditorEvent.DocumentReplaced to detect the switch itself.</remarks>
    public void OnDocumentChanged(Action<Editor, DocumentChange> run) => Changes.Add(run);

    /// <summary>Start on the UI thread. The token is cancelled on replacement, close or caller cancellation.</summary>
    /// <param name="id">Case-sensitive name for Editor.RunAsync. Reusing a name replaces the command.</param>
    /// <param name="run">Return the task for the whole action. Check the token before applying results after a wait.</param>
    /// <param name="shortcut">Optional key binding. A replacement must supply a binding to keep the shortcut.</param>
    public void CommandAsync(
        string id,
        Func<Editor, CancellationToken, Task> run,
        Shortcut? shortcut = null
    ) => Commands[id] = new(run, shortcut);

    /// <summary>Register an asynchronous command under its shortcut ID.</summary>
    /// <param name="shortcut">The key binding shown in Settings. Its ID becomes the command ID.</param>
    /// <param name="run">Return the task for the action. The token is cancelled on document replacement, window close or caller cancellation.</param>
    public void CommandAsync(Shortcut shortcut, Func<Editor, CancellationToken, Task> run) =>
        CommandAsync(shortcut.Id, run, shortcut);

    internal readonly Dictionary<string, Contribution?> Controls = new();
    internal readonly Dictionary<string, EditorCommand?> Commands = new();
    internal readonly List<Shortcut> LocalShortcuts = new();

    /// <summary>Adds a shortcut to Settings for a control that handles its own key events. Use Command instead for automatic dispatch.</summary>
    /// <param name="shortcut">Keep this instance and call Matches in your key handler. Give it a unique, stable ID.</param>
    public void RegisterShortcut(Shortcut shortcut) => LocalShortcuts.Add(shortcut);

    internal readonly Dictionary<(string Menu, string Command), FeatureAction?> FeatureActions = new();

    /// <summary>Show a command in the map's feature menu. The menu reads its current shortcut on opening.</summary>
    /// <param name="command">Registered command ID. Reuse an ID to replace its menu entry.</param>
    /// <param name="label">Text shown beside the shortcut.</param>
    /// <param name="available">Return true for supported selections. Do not change the document here.</param>
    /// <param name="order">Lower numbers appear first.</param>
    /// <param name="group">Optional submenu path, such as Transform/Nudge.</param>
    /// <param name="section">Separate adjacent sections within the same menu.</param>
    /// <param name="groupIcon">Icon for the top-level submenu.</param>
    /// <param name="destructive">Use the warning color for this command's icon.</param>
    /// <param name="promote">Return a main menu order for common selections or null to stay in the group.</param>
    /// <param name="icon">Shared icon name or plugin icon shown beside the command.</param>
    public void FeatureMenu(
        string command,
        string label,
        Func<Editor, bool>? available = null,
        int order = 100,
        string group = "",
        UiIcon? icon = null,
        string section = "",
        UiIcon? groupIcon = null,
        bool destructive = false,
        Func<Editor, int?>? promote = null
    ) =>
        ContextMenu(
            "feature",
            command,
            label,
            available,
            order,
            group,
            icon,
            section,
            groupIcon,
            destructive,
            promote
        );

    /// <summary>Hide a command from the feature menu without removing its shortcut.</summary>
    /// <param name="command">ID passed to FeatureMenu. Buttons and shortcuts can still run the command.</param>
    public void RemoveFeatureMenu(string command) => FeatureActions[("feature", command)] = null;

    /// <summary>Add a command to feature, map, or a plugin-defined context menu. Availability can inspect the editor's pointer, selection and tool. Supply an optional shared or plugin icon beside the command.</summary>
    public void ContextMenu(
        string menu,
        string command,
        string label,
        Func<Editor, bool>? available = null,
        int order = 100,
        string group = "",
        UiIcon? icon = null,
        string section = "",
        UiIcon? groupIcon = null,
        bool destructive = false,
        Func<Editor, int?>? promote = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(menu);
        if (group.Length > 0 && group.Split('/').Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Each submenu needs a title.", nameof(group));
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        FeatureActions[(menu, command)] = new(
            label,
            available,
            order,
            group,
            icon,
            section,
            groupIcon,
            destructive,
            promote
        );
    }

    /// <summary>Remove a command from one named context menu.</summary>
    public void RemoveContextMenu(string menu, string command) => FeatureActions[(menu, command)] = null;

    internal readonly List<(EditorEvent Event, Action<Editor> Run, string Key)> Events = new();
    internal readonly List<(string Action, string Gesture)> Gestures = new();

    /// <summary>Describe a mouse gesture for plugins that display input help.</summary>
    /// <param name="action">Short description shown in shortcut help.</param>
    /// <param name="gesture">Pointer instructions such as Right drag. Register the actual behavior with Input.</param>
    public void Gesture(string action, string gesture) => Gestures.Add((action, gesture));

    internal readonly List<(int Priority, Action<Editor, RoutedEventArgs> Run)> Inputs = new();
    internal readonly List<(string Id, CommandMiddleware Run)> Wrappers = [];
    internal readonly Dictionary<string, Func<string[], CancellationToken, Task<int>>> Cli = new();

    /// <summary>Wrap the final command binding. The first wrapper runs first and finishes last.</summary>
    /// <param name="id">ID of the command to intercept, such as Save. Registration alone does not create a command.</param>
    /// <param name="run">Await the supplied continuation once to proceed, or return without calling it to stop the action.</param>
    public void WrapCommand(string id, CommandMiddleware run) => Wrappers.Add((id, run));

    /// <summary>Register a headless command invoked with --plugin followed by the plugin ID and command name.</summary>
    /// <param name="name">Name after the plugin ID, for example count in --plugin example.map count.</param>
    /// <param name="run">Receives the remaining arguments and a cancellation token. Return zero for success. No editor or window lifecycle is available.</param>
    public void CliCommand(string name, Func<string[], CancellationToken, Task<int>> run) =>
        Cli.Add(name, run);

    /// <summary>Adds a control. Reuse a control or page ID to replace it.</summary>
    /// <param name="id">A case-sensitive name such as center.button.</param>
    /// <param name="slot">Where the control appears. Use Settings for a settings page.</param>
    /// <param name="build">Return a new control with no parent. The inspector calls this again when selection changes.</param>
    /// <param name="order">Lower numbers appear first within the slot. The default is 100.</param>
    public void Add(string id, UiSlot slot, Func<Editor, Control> build, int order = 100)
    {
        if (slot is UiSlot.Settings or UiSlot.Sidebar)
            throw new ArgumentException("Use Settings or Panel for this slot.");
        Controls[id] = new(slot, build, order);
    }

    /// <summary>Contribute a section of the inspector. The first visible section provides the heading.</summary>
    /// <param name="id">Stable section ID.</param>
    /// <param name="title">Heading shown above the inspector.</param>
    /// <param name="visible">Return true when the section applies to this selection or window state.</param>
    /// <param name="build">Build fresh content whenever the inspector refreshes.</param>
    /// <param name="order">Lower numbers appear first.</param>
    public void Inspector(
        string id,
        string title,
        Func<Editor, bool> visible,
        Func<Editor, Control> build,
        int order = 100
    ) => Controls[id] = new(UiSlot.Inspector, build, order, title, Visible: visible);

    /// <summary>Register a full sidebar panel. The first visible panel by order replaces the selection inspector.</summary>
    /// <param name="id">Stable panel ID.</param>
    /// <param name="visible">Return true to request the sidebar. Call RefreshPanels after changing plugin state.</param>
    /// <param name="build">Create the panel once for this window, including its own title and close button.</param>
    /// <param name="order">Lower numbers take priority.</param>
    public void Panel(string id, Func<Editor, bool> visible, Func<Editor, Control> build, int order = 100) =>
        Controls[id] = new(UiSlot.Sidebar, build, order, Visible: visible);

    /// <summary>Adds a page to the Settings dialog. The editor reuses the page when Settings reopens.</summary>
    /// <param name="id">A unique control ID, or an existing page ID to replace.</param>
    /// <param name="title">Page name shown in the sidebar and above the content.</param>
    /// <param name="build">Return a new control for the page body. AtlasForge supplies the title and scrolling.</param>
    /// <param name="order">Lower numbers appear first. The plugin manager always comes last.</param>
    /// <param name="icon">Shared icon name or a handle from Icon. Defaults to settings.</param>
    public void Settings(
        string id,
        string title,
        Func<Editor, Control> build,
        int order = 100,
        UiIcon? icon = null
    ) => Controls[id] = new(UiSlot.Settings, build, order, title, icon ?? (UiIcon)"settings", id);

    /// <summary>Removes a control or settings page. Its commands stay available.</summary>
    /// <param name="id">Exact ID used in Add or Settings.</param>
    public void Remove(string id) => Controls[id] = null;

    /// <summary>Registers an action for Editor.Run. Reusing an ID replaces the action and its shortcut.</summary>
    /// <param name="id">Case-sensitive command name, for example center.go.</param>
    /// <param name="run">Action to run on the UI thread with the current editor.</param>
    /// <param name="shortcut">Optional key binding. Leave it out to run the command only by ID.</param>
    public void Command(string id, Action<Editor> run, Shortcut? shortcut = null) =>
        Commands[id] = new(
            (editor, _) =>
            {
                run(editor);
                return Task.CompletedTask;
            },
            shortcut
        );

    /// <summary>Registers an action under the shortcut’s ID.</summary>
    /// <param name="shortcut">The key binding shown in Settings. Its ID becomes the command ID.</param>
    /// <param name="run">Action to run when the key matches or the editor runs this ID.</param>
    public void Command(Shortcut shortcut, Action<Editor> run) => Command(shortcut.Id, run, shortcut);

    /// <summary>Removes a command and its shortcut. Remove its button separately if needed.</summary>
    /// <param name="id">Exact command ID, for example World.</param>
    public void RemoveCommand(string id) => Commands[id] = null;

    /// <summary>Runs a callback whenever the chosen event occurs. Callbacks run in plugin order except Closed, which runs in reverse.</summary>
    /// <param name="when">The event to listen for.</param>
    /// <param name="run">Receives the editor on the UI thread. Keep frequent callbacks short.</param>
    public void On(EditorEvent when, Action<Editor> run) =>
        Events.Add((when, run, $"event/{when}/{Events.Count}"));

    /// <summary>Handles map pointer events and editor key presses. Higher priorities run first. Later plugins win ties.</summary>
    /// <param name="run">Check the event type before using it. Set Handled to true to stop further plugin input handlers.</param>
    /// <param name="priority">Positive priorities run before the active tool. Zero and negative priorities run after it. Ties use reverse plugin order.</param>
    public void Input(Action<Editor, RoutedEventArgs> run, int priority = 0) => Inputs.Add((priority, run));
}

internal record FeatureAction(
    string Label,
    Func<Editor, bool>? Available,
    int Order,
    string Group,
    UiIcon? Icon,
    string Section,
    UiIcon? GroupIcon,
    bool Destructive,
    Func<Editor, int?>? Promote
);

internal record Contribution(
    UiSlot Slot,
    Func<Editor, Control> Build,
    int Order,
    string Title = "",
    UiIcon? Icon = null,
    string PageId = "",
    Func<Editor, bool>? Visible = null
);

internal record EditorCommand(Func<Editor, CancellationToken, Task> Run, Shortcut? Shortcut);
