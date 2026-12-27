using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using static AtlasForge.Theme;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

/// <summary>One AtlasForge window, including its map, document, tools and settings.</summary>
/// <remarks>
/// Use the editor passed to your plugin callback on the UI thread.
/// Wait for <see cref="EditorEvent.Ready"/> to change the layout or
/// <see cref="EditorEvent.Opened"/> to move the camera after startup.
/// Use <see cref="Commit(EditTransaction,IEnumerable{Key})"/> for edits so the map and undo history stay in sync.
/// </remarks>
public partial class Editor : Window
{
    (double Zoom, Avalonia.Point Center)? lastDetail;

    /// <summary>Draws the map. Set BuildMesh during Starting to change how features are drawn.</summary>
    public readonly MapRenderer Map = new();

    /// <summary>Capture active style rules once before scheduling mesh work. Invoke the returned function per shape.</summary>
    public Func<Shape, FeatureStyle> StyleResolver() => plugins.StyleResolver();

    /// <summary>Current map data and undo history. Use Commit for edits and Replace to load another document.</summary>
    public Document Doc { get; private set; } = new();

    /// <summary>Draws labels, selection and draft geometry above the map. Receives map pointer events.</summary>
    readonly Overlay overlay;

    /// <summary>Holds plugin tools above the map while editing.</summary>
    internal readonly Border toolbar;

    /// <summary>Positions map controls and the inspector without shifting the map itself.</summary>
    readonly Grid body;
    readonly Grid mapControls = new() { ClipToBounds = true };

    /// <summary>Unobstructed map rectangle in surface coordinates after layout, excluding the inspector.</summary>
    public Rect MapViewport => mapControls.Bounds;

    /// <summary>Resizable host for the active panel or inspector.</summary>
    internal readonly Border sidebar;
    readonly Grid pane = new() { RowDefinitions = new("Auto,*,Auto") };

    readonly List<(Func<Editor, bool> Visible, Control Content)> panels = [];
    readonly TextBlock inspectorTitle = T("", 16, Palette.Text, true);
    bool hasActions;

    /// <summary>The visible full sidebar panel, or null when hidden or showing the selection inspector.</summary>
    public Control? SidePanel => sidebar.Child == pane ? null : sidebar.Child;

    /// <summary>Recheck panel visibility after your plugin opens or closes a sidebar panel.</summary>
    /// <param name="preferred">Give this visible panel priority when opening it over another panel.</param>
    public void RefreshPanels(Control? preferred = null)
    {
        var chosen =
            preferred == null
                ? null
                : panels.FirstOrDefault(p => p.Content == preferred && p.Visible(this)).Content;
        chosen ??= panels.FirstOrDefault(p => p.Visible(this)).Content;
        if (SidePanel != chosen)
            sidebar.Child = chosen ?? pane;
        UpdateInspectorVisibility();
    }

    /// <summary>Drag handle between the map controls and the inspector.</summary>
    internal readonly GridSplitter splitter;

    /// <summary>Last inspector width. Restored when the inspector opens again.</summary>
    GridLength inspectorWidth = new(UiMetrics.InspectorWidth);

    /// <summary>Settings pages built once per window and reused each time Settings opens.</summary>
    readonly Control settings;

    /// <summary>Keeps the scroll position until the selected feature changes.</summary>
    readonly ScrollViewer inspectorScroll;

    /// <summary>True after the window opens. Earlier resize events must wait for the initial camera setup.</summary>
    bool started;

    /// <summary>Keeps local data editable at low zoom levels and preserves the saved live map location.</summary>
    bool local;

    /// <summary>The camera shared by the renderer, overlay and downloaders.</summary>
    Camera Cam => Map.Camera;

    /// <summary>Holds controls that plugins build for the current selection.</summary>
    readonly StackPanel inspector = Col(14);

    readonly DispatcherTimer timer = new()
    {
        Interval = TimeSpan.FromMilliseconds(UiMetrics.StatusIntervalMs),
    };

    /// <summary>Name shown in the title bar beside the unsaved edit marker.</summary>
    string documentName = "Untitled";

    /// <summary>Name of the open document shown in the title bar.</summary>
    public string DocumentName
    {
        get => documentName;
        set
        {
            documentName = value;
            Counts();
        }
    }

    /// <summary>True once closing is approved. Prevents a second discard prompt.</summary>
    internal bool closing;

    /// <summary>Blocks conflicting edits and window closure during file operations.</summary>
    bool busy;

    /// <summary>Commands, controls and callbacks active in this window.</summary>
    internal readonly PluginRegistry plugins = new();

    /// <summary>Installed plugins and the choices that will apply at the next startup.</summary>
    internal readonly PluginStore store;

    /// <summary>The shared settings panel. Access it from Ready onward. Use OpenSettings to show it.</summary>
    public Control SettingsContent => settings;

    /// <summary>Opens the settings dialog for this window.</summary>
    public void OpenSettings() => ShowSettings();

    /// <summary>Open a registered settings page by ID. Falls back to the first page.</summary>
    /// <param name="pageId">ID passed to PluginBuilder.Settings. Use plugins for the plugin manager.</param>
    public void OpenSettings(string pageId) => ShowSettings(pageId);

    /// <summary>Current overview provider, if registered.</summary>
    public ITileSource? TileSource => GetService<ITileSource>();

    /// <summary>Map overlay that receives pointer events. Use it as the reference for pointer coordinates.</summary>
    public Overlay Surface => overlay;

    /// <summary>Active editable map provider, if registered.</summary>
    public IDataSource? DataSource => GetService<IDataSource>();

    /// <summary>Map position and zoom. Set Center with Mercator.Project(latitude, longitude), then call View().</summary>
    public Camera Camera => Cam;

    /// <summary>True while a file operation is in progress. Wait before changing the document.</summary>
    public bool IsBusy => busy;

    /// <summary>Block overlapping file operations and closing until the supplied task finishes.</summary>
    /// <param name="operation">Work to run. If the editor is already busy, the work is skipped.</param>
    public async Task RunBusy(Func<Task> operation)
    {
        if (busy)
            return;
        busy = true;
        try
        {
            await operation();
        }
        finally
        {
            busy = false;
        }
    }

    /// <summary>Record the saved changes and file name. Later edits remain unsaved.</summary>
    /// <param name="changes">A copy of Doc.UnsavedChanges when the saved snapshot was taken.</param>
    /// <param name="name">File name to show in the window title.</param>
    /// <param name="pluginSnapshot">Saved plugin data captured alongside changes.</param>
    public void MarkSaved(
        Edit[] changes,
        string name,
        System.Collections.Immutable.ImmutableDictionary<string, PluginValue>? pluginSnapshot = null
    )
    {
        Doc.MarkSaved(changes, pluginSnapshot);
        documentName = name;
        Counts();
        plugins.Notify(EditorEvent.DocumentSaved, this);
    }

    /// <summary>True when the editor treats the map as local data. Check DataSource.Online separately for network state.</summary>
    public bool IsLocal
    {
        get => local;
        set => local = value;
    }

    /// <summary>The View menu button. Use it to show when a layer is active.</summary>
    public Button ViewButton => viewButton;

    /// <summary>Find the last active plugin that implements a shared interface. Returns null if none does.</summary>
    public T? FindPlugin<T>()
        where T : class => plugins.Find<T>();

    /// <summary>Mouse gestures described by the active plugins, in registration order.</summary>
    public IEnumerable<(string Action, string Gesture)> Gestures => plugins.Gestures;

    /// <summary>Active command and control shortcuts for this window, including user changes.</summary>
    public IEnumerable<Shortcut> Shortcuts => plugins.Shortcuts;

    /// <summary>Finds an active shortcut or returns null when its plugin is unavailable.</summary>
    /// <param name="id">Case-sensitive shortcut ID.</param>
    public Shortcut? GetShortcut(string id) => Shortcuts.FirstOrDefault(s => s.Id == id);

    /// <summary>Find plugin-owned artwork by ID. Returns null if unavailable.</summary>
    public UiIcon? GetIcon(string id) => plugins.GetIcon(id);

    /// <summary>Check whether this shortcut is registered in this window.</summary>
    /// <param name="shortcut">Shortcut instance to look for in the current command bindings.</param>
    public bool HasShortcut(Shortcut shortcut) => plugins.HasShortcut(shortcut);

    /// <summary>Dispatch commands in a custom shortcut context. Call in your key handler and assign the result to Handled.</summary>
    public bool DispatchShortcut(ShortcutScope scope, KeyEventArgs key) =>
        !(scope.ProtectTyping && new Chord(key.Key, key.KeyModifiers).IsTypingKey)
        && plugins.Shortcut(this, key, scope);

    /// <summary>Ask plugins to apply unfinished edits. Stop the current action if any plugin returns false.</summary>
    public bool ApplyPendingEdits() => plugins.CheckEdits(true);

    /// <summary>True when a plugin has changes that have not reached the document.</summary>
    public bool HasPendingEdits => !plugins.CheckEdits(false);

    /// <summary>Refresh the map and counts after changing the document without rebuilding the inspector.</summary>
    public void RefreshDocument()
    {
        Hover = null;
        Map.Rebuild(Doc.Index);
        Counts();
        overlay.InvalidateVisual();
        plugins.Notify(EditorEvent.DocumentChanged, this);
    }

    /// <summary>Analyze a copy of live features on a worker, then publish on the UI thread only if the document is unchanged.</summary>
    /// <typeparam name="T">Result passed from the worker to the UI.</typeparam>
    /// <param name="analyze">Read the snapshot on a worker. Avoid editor and control access. Check the token during long loops.</param>
    /// <param name="publish">Apply the result on the UI thread if the original revision is still current.</param>
    /// <param name="token">Optional caller cancellation, combined with DocumentLifetime.</param>
    /// <returns>True if published. False if an edit made the result stale.</returns>
    /// <exception cref="OperationCanceledException">The caller cancelled, the document was replaced or the window closed.</exception>
    /// <remarks>Start on the UI thread. The snapshot excludes deleted features.</remarks>
    public async Task<bool> AnalyzeAsync<T>(
        Func<IReadOnlyList<Feature>, CancellationToken, T> analyze,
        Action<T> publish,
        CancellationToken token = default
    )
    {
        Dispatcher.UIThread.VerifyAccess();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(DocumentLifetime, token);
        var cancellation = linked.Token;
        cancellation.ThrowIfCancellationRequested();
        var document = Doc;
        var revision = document.Revision;
        var snapshot = Array.AsReadOnly(document.Items.Values.ToArray());
        var result = await Task.Run(() => analyze(snapshot, cancellation), cancellation);
        cancellation.ThrowIfCancellationRequested();
        if (Doc != document || document.Revision != revision)
            return false;
        publish(result);
        return true;
    }

    /// <summary>Command IDs registered for this window. Disabled plugins contribute no commands.</summary>
    public IEnumerable<string> Commands => plugins.CommandIds;

    /// <summary>Calls a command by ID.</summary>
    /// <param name="id">Exact command name, for example World.</param>
    /// <returns>True if the command was found, even if its action failed or is still running.</returns>
    public bool Run(string id) => plugins.Run(id, this);

    /// <summary>Checks whether a command is available without running it.</summary>
    /// <param name="id">Case-sensitive command name.</param>
    /// <returns>True if this window has a command with that ID.</returns>
    public bool HasCommand(string id) => plugins.HasCommand(id);

    /// <summary>Settings shared by controls in this window.</summary>
    public PluginPreferences Preferences { get; }

    /// <summary>Update one preference and show any save error.</summary>
    /// <typeparam name="T">A JSON-serializable type.</typeparam>
    /// <param name="key">A stable name prefixed with your plugin ID, such as example.map.labels.</param>
    /// <param name="value">Read this later with Preferences.Get using the same type.</param>
    public void SetPreference<T>(string key, T value)
    {
        if (Preferences.Set(key, value) is string error)
            _ = Alert("Could not save preferences", error);
    }

    /// <summary>Check for a compatible, active dependency.</summary>
    /// <param name="consumer">Your plugin ID from PluginBuilder.Id.</param>
    /// <param name="provider">ID of the plugin you declared as a dependency.</param>
    /// <returns>True when the provider was resolved for this consumer and is active. Check before using optional types.</returns>
    public bool HasDependency(string consumer, string provider) =>
        store.Entries.Any(e => e.Id == consumer && e.Providers.GetValueOrDefault(provider)?.Active == true);

    /// <summary>Return the plugin's current lifecycle state, or null for an unknown ID.</summary>
    /// <param name="id">Stable ID from the plugin manifest. The result describes this session, before any pending restart.</param>
    public PluginState? GetPluginState(string id) => store.Entries.FirstOrDefault(e => e.Id == id)?.State;

    /// <summary>Check whether a particular plugin configured successfully.</summary>
    /// <param name="id">Plugin ID, independent of its file or display name.</param>
    public bool IsPluginActive(string id) => store.Entries.Any(e => e.Id == id && e.Active);

    /// <summary>Resolve a required contract after configuration. Throws if the provider failed to publish it.</summary>
    /// <typeparam name="T">Shared contract used when the service was registered.</typeparam>
    /// <param name="provider">Exact plugin ID, or omit for the last registered provider.</param>
    /// <exception cref="InvalidOperationException">No matching service is registered. Use GetService when the provider is optional.</exception>
    public T RequireService<T>(string? provider = null)
        where T : class =>
        GetService<T>(provider)
        ?? throw new InvalidOperationException($"Missing service {typeof(T).FullName}");

    /// <summary>Service contracts available in this window.</summary>
    public IEnumerable<Type> ServiceTypes => plugins.ServiceTypes;

    /// <summary>Look up a service by plugin ID. Omit the ID for the last registered provider. Returns null when missing.</summary>
    /// <typeparam name="T">Exact type used with PluginBuilder.Service, usually an interface.</typeparam>
    /// <param name="provider">Optional plugin ID. Use GetCapability when the user chooses the provider.</param>
    public T? GetService<T>(string? provider = null)
        where T : class => plugins.GetService<T>(provider);

    /// <summary>All providers of this contract, keyed by plugin ID.</summary>
    /// <typeparam name="T">Shared type to look up.</typeparam>
    /// <returns>A snapshot keyed by provider ID, empty if no providers published this type.</returns>
    public IReadOnlyDictionary<string, T> GetServices<T>()
        where T : class => plugins.GetServices<T>();

    /// <summary>Resolve a declared capability against the provider selected for this window.</summary>
    /// <typeparam name="T">Service interface promised by the capability, such as ISnappingService.</typeparam>
    /// <param name="consumer">Your plugin ID from PluginBuilder.Id.</param>
    /// <param name="capability">Identifier used in RequiresCapability or OptionalCapability, such as atlas.snapping.</param>
    /// <returns>The selected provider’s service, or null when unavailable, undeclared or unpublished.</returns>
    public T? GetCapability<T>(string consumer, string capability)
        where T : class =>
        store.Entries.FirstOrDefault(e => e.Id == consumer)?.Capabilities.GetValueOrDefault(capability)
            is { Active: true } provider
            ? GetService<T>(provider.Id)
            : null;

    /// <summary>Check for an installed graphics pass by ID.</summary>
    /// <param name="id">Pass ID from RenderPass. This checks registration, not whether shaders linked successfully.</param>
    public bool HasRenderPass(string id) => Map.Pipeline.Passes.ContainsKey(id);

    /// <summary>Observe cancellation when the current document is replaced or the window closes.</summary>
    public CancellationToken DocumentLifetime => plugins.Lifetime;

    /// <summary>Wait for completion. Returns false for missing, failed or cancelled commands.</summary>
    /// <param name="id">Registered command ID. Use HasCommand to check before calling.</param>
    /// <param name="token">Optional caller cancellation. Commands must observe cancellation themselves.</param>
    /// <returns>True when the command chain returns normally, including when a wrapper deliberately skips the action.</returns>
    public Task<bool> RunAsync(string id, CancellationToken token = default) =>
        plugins.RunAsync(id, this, token);

    // Keep the dispatcher responsive while asynchronous hooks finish at synchronous window boundaries.
    static void CompleteLifecycle(Task task)
    {
        if (!task.IsCompleted)
        {
            var frame = new Avalonia.Threading.DispatcherFrame();
            task.GetAwaiter()
                .OnCompleted(() => Avalonia.Threading.Dispatcher.UIThread.Post(() => frame.Continue = false));
            Avalonia.Threading.Dispatcher.UIThread.PushFrame(frame);
        }
        task.GetAwaiter().GetResult();
    }

    void DocumentUpdated(DocumentChange change) => plugins.Changed(this, change);

    /// <summary>Creates a new editor window. Plugins normally use the window passed to their callbacks.</summary>
    public Editor()
        : this(null) { }

    /// <summary>Builds the map, activates plugins and assembles the window before raising Ready.</summary>
    /// <param name="configuration">Plugin choices for this window. Pass null to load the usual settings.</param>
    internal Editor(PluginStore? configuration)
    {
        Width = UiMetrics.InitialWidth;
        Height = UiMetrics.InitialHeight;
        MinWidth = UiMetrics.MinWindowWidth;
        MinHeight = UiMetrics.MinWindowHeight;
        Background = Base;
        Foreground = Palette.Text;
        FontSize = UiMetrics.BodyFont;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        overlay = new Overlay { Focusable = true, ClipToBounds = true };

        local = true;

        Map.Log = PluginHost.Log;
        Map.Error = PluginHost.Log;
        Map.Updated = overlay.InvalidateVisual;
        var dataRoot = PluginHost.DataRoot;
        Preferences = new(
            PluginHost.Args.Contains("--smoke") ? null : Path.Combine(dataRoot, "preferences.json")
        );
        store = configuration ?? new PluginStore(dataRoot, PluginHost.Args.Contains("--smoke"));
        plugins.Activate(
            new PluginEntry("atlas.validation", "Validation", () => new ValidationPanel()),
            dataRoot
        );
        plugins.Start(store.Entries, dataRoot, PluginHost.Args.Contains("--safe-mode"));
        Doc.Changed += DocumentUpdated;
        Map.Pipeline = plugins.Graphics();
        CompleteLifecycle(plugins.InitializeAsync(this, () => Map.Pipeline = plugins.Graphics()));
        BindRules();
        InitializeLayers();
        overlays = plugins.ResolveOverlays(this);
        overlay.Draw = dc =>
        {
            if (Camera.Overview)
                plugins.WithSource<ITileSource>(s => s.Draw(this, dc));
            foreach (var layer in Layers)
                layer.Draw(dc);
            overlays.Draw(dc);
        };
        var logo = Row(8, Icon("brand", Mint, 27), T("AtlasForge", UiMetrics.TitleFont, Palette.Text, true));
        logo.Margin = new(0, 0, 15, 0);
        var left = Row(4, logo);
        plugins.Populate(UiSlot.HeaderLeft, left, this);
        BuildModes();
        var right = Row(6);
        plugins.Populate(UiSlot.HeaderRight, right, this);
        if (
            plugins.Has(UiSlot.ViewMenu)
            || Layers.Count > 0
            || GetServices<IDataSource>().Count > 1
            || GetServices<ITileSource>().Count > 1
        )
        {
            ConfigureViewMenu();
            right.Children.Add(viewButton);
        }
        right.Children.Add(Btn("Settings", () => ShowSettings(), "settings", "Settings", flat: true));
        var header = new Border
        {
            MinHeight = 60,
            Padding = new(17, 11),
            Background = Palette.Panel,
            BorderBrush = Edge,
            BorderThickness = new(0, 0, 0, 1),
            Child = Columns("*,Auto", new WrapPanel { Children = { left, modeButtons } }, right),
        };
        plugins.Populate(UiSlot.OverviewTools, overviewTools, this);
        plugins.Populate(UiSlot.Tools, tools, this);
        toolbar = Card(Row(0, tools, overviewTools), Palette.Panel, 5);
        toolbar.HorizontalAlignment = HorizontalAlignment.Center;
        toolbar.VerticalAlignment = VerticalAlignment.Top;
        toolbar.Margin = new(0, 16);
        RefreshToolbars();
        mapControls.Children.Add(toolbar);
        plugins.Populate(UiSlot.Map, mapControls, this);
        var credits = Col(2, T("© OpenStreetMap contributors  ·  ODbL", UiMetrics.CaptionFont, Muted));
        plugins.Populate(UiSlot.Attribution, credits, this);
        foreach (var layer in Layers.Where(l => l.Attribution != ""))
        {
            var note = T(layer.Attribution, UiMetrics.CaptionFont, Muted);
            note.IsVisible = layer.Visible;
            layer.Changed += () => note.IsVisible = layer.Visible;
            credits.Children.Add(note);
        }
        var credit = Card(credits, Palette.Panel, 5, 5);
        credit.HorizontalAlignment = HorizontalAlignment.Right;
        credit.VerticalAlignment = VerticalAlignment.Bottom;
        credit.Margin = new(12);
        ToolTip.SetTip(credit, "https://www.openstreetmap.org/copyright");
        mapControls.Children.Add(credit);
#if DEBUG
        var diagnostic = Note("");
        diagnostic.Foreground = Warn;
        diagnostic.MaxLines = 5;
        var shaderBanner = Card(diagnostic, Palette.Panel, 12);
        shaderBanner.Margin = new(20, 78, 76, 0);
        shaderBanner.VerticalAlignment = VerticalAlignment.Top;
        shaderBanner.IsVisible = false;
        mapControls.Children.Add(shaderBanner);
        Map.ShaderReloaded += error =>
        {
            shaderBanner.IsVisible = error != null;
            diagnostic.Text = error == null ? "" : "Shader error · " + error;
            ToolTip.SetTip(shaderBanner, error);
        };
#endif
        var title = Columns(
            "*,Auto",
            inspectorTitle,
            Btn(
                "",
                () =>
                {
                    if (ApplyPendingEdits())
                        Select(null);
                },
                "close",
                "Deselect",
                flat: true
            )
        );
        title.Margin = new(16, 9, 9, 7);
        pane.Children.Add(title);
        inspector.Margin = new(17, 6, 17, 18);
        inspectorScroll = new ScrollViewer
        {
            Content = inspector,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
        Grid.SetRow(inspectorScroll, 1);
        pane.Children.Add(inspectorScroll);
        var buttons = new DockPanel { LastChildFill = false };
        plugins.Populate(UiSlot.InspectorActions, buttons, this);
        hasActions = buttons.Children.Count > 0;
        var actions = new Border
        {
            BorderBrush = Edge,
            BorderThickness = new(0, 1, 0, 0),
            Padding = new(16, 3),
            Child = buttons,
            IsVisible = buttons.Children.Count > 0,
        };
        Grid.SetRow(actions, 2);
        pane.Children.Add(actions);
        settings = BuildSettings();
        sidebar = new Border
        {
            Background = Palette.Panel,
            BorderBrush = Edge,
            BorderThickness = new(1, 0, 0, 0),
            Child = pane,
        };
        splitter = new GridSplitter
        {
            ResizeDirection = GridResizeDirection.Columns,
            Background = Edge,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        ToolTip.SetTip(splitter, "Drag to resize inspector");
        // Only the controls make room for the inspector. Keep camera and pointer coordinates fixed.
        body = Columns($"*,4,{UiMetrics.InspectorWidth}", mapControls, splitter, sidebar);
        var mapArea = new Grid { ClipToBounds = true, Background = Base };
        mapArea.Children.Add(Map);
        mapArea.Children.Add(overlay);
        mapArea.Children.Add(body);
        // Allow a dock and the inspector to share a narrow window without clipping the inspector.
        body.SizeChanged += (_, _) =>
        {
            var minimum = Math.Clamp(body.Bounds.Width - UiMetrics.InspectorWidth - 4, 300, 620);
            body.ColumnDefinitions[0].MinWidth = minimum;
            body.ColumnDefinitions[2].MaxWidth = Math.Max(318, body.Bounds.Width - minimum - 4);
        };
        foreach (var (item, control) in plugins.Build(UiSlot.Sidebar, this))
            panels.Add((plugins.Visibility(item), control));
        RefreshPanels();
        var statusLeft = Row(12);
        plugins.Populate(UiSlot.StatusLeft, statusLeft, this);
        var indicators = Row(12, jobs);
        plugins.Populate(UiSlot.Status, indicators, this);
        indicators.HorizontalAlignment = HorizontalAlignment.Right;
        var bottom = new Border
        {
            Padding = new(15, 7),
            Background = Base,
            Child = Columns("Auto,*", statusLeft, indicators),
        };
        var root = new Grid { RowDefinitions = new("Auto,*,36") };
        var center = DockWorkspace(mapArea);
        Grid.SetRow(center, 1);
        Grid.SetRow(bottom, 2);
        root.Children.Add(header);
        root.Children.Add(center);
        root.Children.Add(bottom);
        Content = root;
        Map.SizeChanged += (_, _) =>
        {
            if (started)
                View(false);
        };
        overlay.PointerPressed += Press;
        overlay.PointerMoved += Move;
        overlay.PointerReleased += Release;
        overlay.PointerCaptureLost += (_, _) =>
        {
            InvokeTool(tool => tool.CaptureLost(this));
            plugins.Notify(EditorEvent.PointerCaptureLost, this);
            overlay.InvalidateVisual();
        };
        overlay.PointerWheelChanged += (_, e) => RouteInput(e);
        AddHandler(KeyDownEvent, Keys, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Closing += (_, e) =>
        {
            if (closing)
                return;
            if (busy)
            {
                e.Cancel = true;
                return;
            }
            if (Unsaved)
            {
                e.Cancel = true;
                ConfirmClose();
            }
        };
        Closed += (_, _) =>
        {
            runtimeReady = false;
            DeactivateTool();
            modeSession?.Dispose();
            foreach (var layer in Layers)
                layer.Reset();
            foreach (var handle in temporary.ToArray())
                handle.Dispose();
            Doc.Changed -= DocumentUpdated;
            plugins.EndLifetime(false);
            CompleteLifecycle(plugins.ShutdownAsync(this));
            timer.Stop();
        };
        timer.Tick += (_, _) => plugins.Notify(EditorEvent.Tick, this);
        Opened += (_, _) =>
        {
            started = true;
            timer.Start();
            ResetTool();
            plugins.Notify(EditorEvent.Opening, this);
            View(false);
            plugins.Notify(EditorEvent.Opened, this);
        };
        runtimeReady = true;
        plugins.Notify(EditorEvent.Ready, this);
    }

    /// <summary>Creates a button that looks up the command on each click so plugin overrides work.</summary>
    /// <param name="title">Button text. Use an empty string for an icon alone.</param>
    /// <param name="icon">Shared icon name or a handle from PluginBuilder.Icon.</param>
    /// <param name="shortcut">Supplies the command ID and the tooltip.</param>
    /// <param name="accent">Highlight the button as a primary action.</param>
    /// <param name="flat">Remove the normal button background.</param>
    public Button CommandButton(
        string title,
        UiIcon icon,
        Shortcut shortcut,
        bool accent = false,
        bool flat = false
    ) => Btn(title, () => Run(shortcut.Id), icon, shortcut, accent, flat);

    /// <summary>Merges downloaded features in small batches so the window stays responsive.</summary>
    /// <param name="items">Features to add without replacing existing objects.</param>
    /// <param name="token">Stops further batches when the download is canceled or the document changes.</param>
    public async Task MergeAsync(List<Feature> items, CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, DocumentLifetime);
        token = linked.Token;
        // Bound time on the UI thread even when a dense cell contains tens of thousands of objects.
        var stamp = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var group in items.Chunk(UiMetrics.MergeBatchSize))
        {
            token.ThrowIfCancellationRequested();
            Doc.Merge(group);
            if (System.Diagnostics.Stopwatch.GetElapsedTime(stamp).TotalMilliseconds < 3)
                continue;
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            stamp = System.Diagnostics.Stopwatch.GetTimestamp();
        }
        token.ThrowIfCancellationRequested();
        Map.Rebuild(Doc.Index);
        Counts();
        plugins.Notify(EditorEvent.DocumentChanged, this);
    }

    /// <summary>Refreshes the title after a document change.</summary>
    void Counts()
    {
        Title = $"{(Doc.Dirty ? "* " : "")}{documentName}  —  AtlasForge";
    }

    /// <summary>Applies camera changes and refreshes the map. Call this after setting Center or Zoom.</summary>
    /// <param name="remember">Use false for a temporary view. By default the editor remembers live views above world zoom.</param>
    /// <example>
    /// <code>
    /// editor.Camera.Center = Mercator.Project(41.5868, -93.625);
    /// editor.Camera.Zoom = 17;
    /// editor.View(remember: false);
    /// </code>
    /// </example>
    public void View(bool remember = true)
    {
        Cam.Size = Map.Bounds.Size;
        if (Cam.Size.Width <= 0 || Cam.Size.Height <= 0)
            return;
        Cam.Constrain();

        bool browse = false;
        if (!local)
            plugins.WithSource<ITileSource>(s => browse = s.UseOverview(Cam));
        if (
            browse
            && !Cam.Overview
            && activeTool?.Options.AllowOverview != true
            && (!CanLeaveTool(null) || !ApplyPendingEdits())
        )
        {
            if (lastDetail is { } previous)
                (Cam.Zoom, Cam.Center) = previous;
            browse = false;
        }
        if (!browse)
            lastDetail = (Cam.Zoom, Cam.Center);
        if (remember)
            plugins.Notify(EditorEvent.RememberView, this);
        if (browse != Cam.Overview)
        {
            if (browse && ActiveTool != null && activeTool?.Options.AllowOverview != true)
                ResetTool(useDefault: false, preserveSelection: true);
            Cam.Overview = browse;
            Hover = null;

            RefreshToolbars();

            RefreshPanels();
            overlay.Cursor = new(browse ? StandardCursorType.Hand : StandardCursorType.Arrow);
            if (!browse && ActiveTool == null)
                ResetTool(ActiveMode?.EntryTool, preserveSelection: true);
            plugins.Notify(EditorEvent.OverviewChanged, this);
        }
        plugins.WithSource<IDataSource>(s => s.ViewChanged(this));
        plugins.WithSource<ITileSource>(s => s.ViewChanged(this));
        foreach (var layer in Layers)
            layer.Update();
        plugins.Notify(EditorEvent.ViewChanged, this);
        Map.RequestNextFrameRendering();
        overlay.InvalidateVisual();
    }

    /// <summary>Shows the active panel or inspector and restores its previous width.</summary>
    void UpdateInspectorVisibility()
    {
        bool visible =
            SidePanel != null
            || !Cam.Overview
                && (
                    inspector.Children.Count > 0 || hasActions && Selected is { } key && Doc.Find(key) != null
                );
        if (visible == sidebar.IsVisible)
            return;
        var column = body.ColumnDefinitions[2];
        if (!visible)
            inspectorWidth = column.Width;
        sidebar.IsVisible = splitter.IsVisible = visible;
        column.MinWidth = visible ? 318 : 0;
        column.Width = visible ? inspectorWidth : new GridLength(0);
        body.ColumnDefinitions[1].Width = new GridLength(visible ? 4 : 0);
    }
}
