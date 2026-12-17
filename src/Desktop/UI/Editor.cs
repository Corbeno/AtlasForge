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

/// <summary>Built-in map tools. Use Editor.SetMode to switch tools.</summary>
public enum Tool
{
    /// <summary>Select features or drag an existing node.</summary>
    Select,

    /// <summary>Place one node at the next click.</summary>
    Point,

    /// <summary>Draw a path by clicking successive nodes.</summary>
    Way,

    /// <summary>Draw a closed shape with at least three distinct nodes.</summary>
    Area,
}

/// <summary>One AtlasForge window, including its map, document, tools and settings.</summary>
/// <remarks>
/// Use the editor passed to your plugin callback on the UI thread.
/// Wait for <see cref="EditorEvent.Ready"/> to change the layout or
/// <see cref="EditorEvent.Opened"/> to move the camera after startup.
/// Use <see cref="Commit"/> for edits so the map and undo history stay in sync.
/// </remarks>
/// <example>
/// Show the selected feature’s name when the selection changes.
/// <code>
/// plugin.On(EditorEvent.SelectionChanged, editor =>
/// {
///     if (editor.Selected is { } key &amp;&amp; editor.Doc.Find(key) is { } feature)
///         editor.Status(feature.Title);
/// });
/// </code>
/// </example>
public partial class Editor : Window
{
    /// <summary>Draws the map. Set BuildMesh during Starting to change how features are drawn.</summary>
    public readonly MapRenderer Map = new();

    /// <summary>Current map data and undo history. Use Commit for edits and Replace to load another document.</summary>
    public Document Doc = new();

    /// <summary>Draws labels, selection and draft geometry above the map. Receives map pointer events.</summary>
    readonly Overlay overlay;

    /// <summary>Fetches editable OSM features for the visible area and merges them into the document on demand.</summary>
    Downloader? loader;

    /// <summary>Loads the map images used when zoomed out beyond the editing range.</summary>
    internal readonly Overview Tiles;

    /// <summary>Holds plugin tools above the map while editing.</summary>
    readonly Border toolbar;

    /// <summary>Positions map controls and the inspector without shifting the map itself.</summary>
    readonly Grid body;

    /// <summary>Inspector panel shown when a node or way is selected in editing mode.</summary>
    readonly Border sidebar;

    /// <summary>Drag handle between the map controls and the inspector.</summary>
    readonly GridSplitter splitter;

    /// <summary>Last inspector width. Restored when the inspector opens again.</summary>
    GridLength inspectorWidth = new(UiMetrics.InspectorWidth);

    /// <summary>Settings pages built once per window and reused each time Settings opens.</summary>
    readonly Control settings;

    /// <summary>Keeps the scroll position until the selected feature changes.</summary>
    readonly ScrollViewer inspectorScroll;

    /// <summary>Camera position to restore when leaving the world overview.</summary>
    (Point Center, double Zoom)? previousView;

    /// <summary>File that stores the startup location. Null disables reading and saving it.</summary>
    string? viewPath = Program.Args.Contains("--smoke") ? null : MapView.FilePath;

    /// <summary>Latest camera position waiting to be saved. Null when no write is pending.</summary>
    MapView? pendingView;

    /// <summary>Earliest Environment.TickCount64 value at which the timer should save the pending view.</summary>
    long saveAfter;

    /// <summary>True after the window opens. Earlier resize events must wait for the initial camera setup.</summary>
    bool started;

    /// <summary>Keeps local data editable at low zoom levels and preserves the saved live map location.</summary>
    bool local;

    /// <summary>The camera shared by the renderer, overlay and downloaders.</summary>
    Camera Cam => Map.Camera;

    /// <summary>Holds controls that plugins build for the current selection.</summary>
    readonly StackPanel inspector = Col(14);

    /// <summary>Latest message shown at the bottom left of the window.</summary>
    readonly TextBlock status = T("Starting…", UiMetrics.SmallFont, Mint);

    /// <summary>Number of shapes in the current map index.</summary>
    readonly TextBlock stats = T("", UiMetrics.SmallFont, Muted);

    /// <summary>Current zoom level shown in the status bar.</summary>
    readonly TextBlock zoom = T("", UiMetrics.SmallFont, Text, true);

    /// <summary>Shows the map center after a view change and the pointer location as it moves.</summary>
    readonly TextBlock coords = T("", UiMetrics.SmallFont, Muted);

    /// <summary>Shows draw calls while editing and tile progress in overview mode.</summary>
    readonly TextBlock gpu = T("GPU", UiMetrics.SmallFont, Muted);

    /// <summary>Number of changed features shown in the inspector footer.</summary>
    readonly TextBlock changes = T("", UiMetrics.SmallFont, Mint, true);

    /// <summary>Updates rendering statistics and saves the camera after movement stops.</summary>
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
    bool closing;

    /// <summary>Blocks conflicting edits and window closure during file operations.</summary>
    bool busy;

    /// <summary>Commands, controls and callbacks active in this window.</summary>
    readonly PluginRegistry plugins = new();

    /// <summary>Installed plugins and the choices that will apply at the next startup.</summary>
    readonly PluginStore store;

    /// <summary>The shared settings panel. Access it from Ready onward. Use OpenSettings to show it.</summary>
    public Control SettingsContent => settings;

    /// <summary>Opens the settings dialog for this window.</summary>
    public void OpenSettings() => ShowSettings();

    /// <summary>Open a registered settings page by ID. Falls back to the first page.</summary>
    public void OpenSettings(string pageId) => ShowSettings(pageId);

    /// <summary>Overview tile manager. Ready counts loaded tiles and Total counts visible tiles.</summary>
    public Overview OverviewTiles => Tiles;

    /// <summary>Map overlay that receives pointer events. Use it as the reference for pointer coordinates.</summary>
    public Overlay Surface => overlay;

    /// <summary>Live OSM data loader. Check Downloads.Live to see whether downloads are enabled.</summary>
    public Downloader Downloads => loader ??= new(Cam, MergeAsync, Status) { Live = false };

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

    /// <summary>Record the saved revision and file name. Later edits remain unsaved.</summary>
    /// <param name="revision">The value of Doc.State when the saved snapshot was taken.</param>
    /// <param name="name">File name to show in the window title.</param>
    public void MarkSaved(long revision, string name)
    {
        Doc.Saved = revision;
        documentName = name;
        Counts();
    }

    /// <summary>True when the editor treats the map as local data. Check Downloads.Live separately for network state.</summary>
    public bool IsLocal
    {
        get => local;
        set => local = value;
    }

    /// <summary>Allow overview tiles below editing zoom when a plugin supplies them.</summary>
    public bool OverviewEnabled { get; set; }

    /// <summary>Last detailed view, or the saved location when starting at world scale.</summary>
    public (Point Center, double Zoom)? PreviousView => previousView;

    /// <summary>The View menu button. Use it to show when a layer is active.</summary>
    public Button ViewButton => viewButton;

    /// <summary>Find the last active plugin that implements a shared interface. Returns null if none does.</summary>
    public T? FindPlugin<T>()
        where T : class => plugins.Find<T>();

    /// <summary>Mouse gestures described by the active plugins, in registration order.</summary>
    public IEnumerable<(string Action, string Gesture)> Gestures => plugins.Gestures;

    /// <summary>Check whether a command uses this key binding.</summary>
    public bool HasShortcut(Shortcut shortcut) => plugins.HasShortcut(shortcut);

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

    /// <summary>Current message in the bottom bar. Use Status to change it.</summary>
    public string? StatusText => status.Text;

    /// <summary>Command IDs registered for this window. Disabled plugins contribute no commands.</summary>
    public IEnumerable<string> Commands => plugins.CommandIds;

    /// <summary>Calls a command by ID.</summary>
    /// <param name="id">Exact command name, for example Keybinds.Fit.Id.</param>
    /// <returns>True if the command was found, even if its action failed or is still running.</returns>
    public bool Run(string id) => plugins.Run(id, this);

    /// <summary>Checks whether a command is available without running it.</summary>
    /// <param name="id">Case-sensitive command name.</param>
    /// <returns>True if this window has a command with that ID.</returns>
    public bool HasCommand(string id) => plugins.HasCommand(id);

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

        Tiles = new(Cam, Redraw, Status);

        overlay = new Overlay(
            Map,
            Tiles,
            () => new(Doc, Selected, Hover, Drag, DragAt, Mouse, Draft, Mode == Tool.Area),
            Mint,
            Palette.Text,
            Deep
        )
        {
            Focusable = true,
            ClipToBounds = true,
        };
        overlay.Names = Map.Nodes = false;
        local = true;
        void Redraw() => overlay?.InvalidateVisual();
        Map.Log = Program.Log;
        Map.Status = Status;
        Map.Updated = () =>
        {
            overlay.InvalidateVisual();
            ToolTip.SetTip(gpu, Map.Device);
        };
        var dataRoot = Path.GetDirectoryName(MapView.FilePath)!;
        store = configuration ?? new PluginStore(dataRoot, Program.Args.Contains("--smoke"));
        foreach (var entry in store.Entries)
            if (entry.Bundled || !Program.Args.Contains("--safe-mode"))
                plugins.Activate(entry, dataRoot);
        Map.Pipeline = plugins.Graphics();
        plugins.Notify(EditorEvent.Starting, this);
        var logo = Row(8, Icon("brand", Mint, 27), T("AtlasForge", UiMetrics.TitleFont, Palette.Text, true));
        logo.Margin = new(0, 0, 15, 0);
        var left = Row(4, logo);
        plugins.Populate(UiSlot.HeaderLeft, left, this);
        var right = Row(6);
        plugins.Populate(UiSlot.HeaderRight, right, this);
        if (plugins.Has(UiSlot.ViewMenu))
        {
            ConfigureViewMenu();
            right.Children.Insert(Math.Max(0, right.Children.Count - 1), viewButton);
        }
        right.Children.Add(Btn("Settings", () => ShowSettings(), "settings", "Settings", flat: true));
        var header = new Border
        {
            Padding = new(17, 11),
            Background = Palette.Panel,
            BorderBrush = Edge,
            BorderThickness = new(0, 0, 0, 1),
            Child = Columns("Auto,*,Auto", left, new Border(), right),
        };
        var mapControls = new Grid { ClipToBounds = true };
        var tools = Row(3);
        plugins.Populate(UiSlot.Tools, tools, this);
        toolbar = Card(tools, Palette.Panel, 5);
        toolbar.HorizontalAlignment = HorizontalAlignment.Center;
        toolbar.VerticalAlignment = VerticalAlignment.Top;
        toolbar.Margin = new(0, 16);
        if (tools.Children.Count > 0)
            mapControls.Children.Add(toolbar);
        plugins.Populate(UiSlot.Map, mapControls, this);
        var credits = Col(2, T("© OpenStreetMap contributors  ·  ODbL", UiMetrics.CaptionFont, Muted));
        plugins.Populate(UiSlot.Attribution, credits, this);
        var credit = Card(credits, Palette.Panel, 5, 5);
        credit.HorizontalAlignment = HorizontalAlignment.Right;
        credit.VerticalAlignment = VerticalAlignment.Bottom;
        credit.Margin = new(12);
        ToolTip.SetTip(credit, "https://www.openstreetmap.org/copyright");
        mapControls.Children.Add(credit);
#if DEBUG
        // Keep compiler errors visible even while live map downloads update the status bar.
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
        var pane = new Grid { RowDefinitions = new("Auto,*,Auto") };
        var title = Columns(
            "*,Auto",
            T("OpenStreetMap feature", 16, Palette.Text, true),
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
        var buttons = Row(4);
        plugins.Populate(UiSlot.InspectorActions, buttons, this);
        var actions = new Border
        {
            BorderBrush = Edge,
            BorderThickness = new(0, 1, 0, 0),
            Padding = new(16, 6),
            Child = Columns("*,Auto", changes, buttons),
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
        body.ColumnDefinitions[0].MinWidth = 620;
        UpdateInspectorVisibility();
        var indicators = Row(12, stats, Rule(true), gpu, Rule(true), coords, zoom);
        plugins.Populate(UiSlot.Status, indicators, this);
        var bottom = new Border
        {
            Padding = new(15, 7),
            Background = Base,
            Child = Columns("*,Auto", status, indicators),
        };
        var root = new Grid { RowDefinitions = new("60,*,36") };
        Grid.SetRow(mapArea, 1);
        Grid.SetRow(bottom, 2);
        root.Children.Add(header);
        root.Children.Add(mapArea);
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
            plugins.Notify(EditorEvent.PointerCaptureLost, this);
            Drag = null;
            overlay.InvalidateVisual();
        };
        overlay.PointerWheelChanged += (_, e) => plugins.Input(this, e);
        AddHandler(KeyDownEvent, Keys, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Closing += (_, e) =>
        {
            if (closing)
                return;
            if (busy)
            {
                e.Cancel = true;
                Status("Wait for the file operation to finish.");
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
            plugins.Notify(EditorEvent.Closed, this);
            timer.Stop();
            SaveView();
            loader?.Reset(false);
            Tiles.Dispose();
        };
        timer.Tick += (_, _) =>
        {
            if (pendingView != null && Environment.TickCount64 >= saveAfter)
                SaveView();
            gpu.Text =
                Cam.Overview ? $"Map  ·  {Tiles.Ready}/{Tiles.Total}"
                : Map.Device == null ? "GPU starting"
                : $"GPU  ·  {Map.Draws} draws";
        };
        Opened += (_, _) =>
        {
            started = true;
            Status("Ready");
            timer.Start();
            SetMode(Tool.Select);
            if (local)
            {
                Cam.Zoom = MapDefaults.DetailZoom;
                View(false);
            }
            else
                StartMap(Program.Args.Contains("--world"));
            plugins.Notify(EditorEvent.Opened, this);
        };
        plugins.Notify(EditorEvent.Ready, this);
    }

    /// <summary>Creates a button that looks up the command on each click so plugin overrides work.</summary>
    /// <param name="title">Button text. Use an empty string for an icon alone.</param>
    /// <param name="icon">Bundled icon name without the file extension.</param>
    /// <param name="shortcut">Supplies the command ID and the tooltip.</param>
    /// <param name="accent">Highlight the button as a primary action.</param>
    /// <param name="flat">Remove the normal button background.</param>
    public Button CommandButton(
        string title,
        string icon,
        Shortcut shortcut,
        bool accent = false,
        bool flat = false
    ) => Btn(title, () => Run(shortcut.Id), icon, shortcut, accent, flat);

    /// <summary>Merges downloaded features in small batches so the window stays responsive.</summary>
    /// <param name="items">Features to add without replacing existing objects.</param>
    /// <param name="token">Stops further batches when the download is canceled or the document changes.</param>
    public async Task MergeAsync(List<Feature> items, CancellationToken token)
    {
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

    /// <summary>Refreshes the title and object counts after a document change.</summary>
    void Counts()
    {
        stats.Text = $"{Doc.Index.Shapes.Count:N0} objects";
        changes.Text = Doc.Changes == 0 ? "No changes" : $"{Doc.Changes:N0} changed";
        Title = $"{(Doc.Dirty ? "* " : "")}{documentName}  —  AtlasForge";
    }

    /// <summary>Updates the message in the bottom bar and raises StatusChanged.</summary>
    /// <param name="message">Short text for the user. The next status update replaces it.</param>
    /// <remarks>Calling this inside a StatusChanged handler will trigger the same handler again.</remarks>
    public void Status(string message)
    {
        status.Text = message;
        ToolTip.SetTip(status, message);
        status.Foreground = message.StartsWith("Paused ·") ? Warn : Mint;
        plugins.Notify(EditorEvent.StatusChanged, this);
    }

    /// <summary>Restores the last saved view or shows the world on first launch.</summary>
    /// <param name="forceWorld">Open at world scale and keep the saved location available for return.</param>
    void StartMap(bool forceWorld)
    {
        var saved = viewPath == null ? null : MapView.Read(viewPath);
        if (saved != null && !forceWorld)
        {
            Cam.Center = saved.Center();
            Cam.Zoom = saved.Zoom;
        }
        else
        {
            if (saved != null)
                previousView = (saved.Center(), saved.Zoom);
            Cam.Center = Mercator.Project(0, 0);
            Cam.Zoom = 0;
        }
        View(false);
    }

    /// <summary>Writes the pending startup location, if any, and reports a failed write in the status bar.</summary>
    void SaveView()
    {
        if (pendingView == null || viewPath == null)
            return;
        if (!pendingView.Save(viewPath))
            Status("Could not save the startup location");
        pendingView = null;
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
        // Panning updates memory only. Flush once after motion settles, or when closing.
        if (remember && viewPath != null && !local && Cam.Zoom > Cam.WorldZoom)
        {
            pendingView = MapView.From(Cam);
            saveAfter = Environment.TickCount64 + UiMetrics.ViewSaveDelayMs;
        }
        bool browse = Cam.UseTiles(local || !OverviewEnabled);
        if (browse != Cam.Overview)
        {
            Cam.Overview = browse;
            Hover = null;
            Drag = null;

            toolbar.IsVisible = !browse;

            UpdateInspectorVisibility();
            overlay.Cursor = new(
                browse ? StandardCursorType.Hand
                : Mode == Tool.Select ? StandardCursorType.Arrow
                : StandardCursorType.Cross
            );
            plugins.Notify(EditorEvent.OverviewChanged, this);
        }
        if (!browse && Cam.Zoom >= Camera.EditingZoom)
            previousView = (Cam.Center, Cam.Zoom);
        plugins.Notify(EditorEvent.ViewChanged, this);
        Map.RequestNextFrameRendering();
        overlay.InvalidateVisual();
        zoom.Text = $"Z {Cam.Zoom:F1}";
        coords.Text = Mercator.Format(Cam.Center);
    }

    /// <summary>Shows the inspector for an existing node or way and restores its previous width.</summary>
    void UpdateInspectorVisibility()
    {
        bool visible =
            plugins.Has(UiSlot.Inspector)
            && !Cam.Overview
            && Selected is { Type: Kind.Node or Kind.Way } key
            && Doc.Find(key) != null;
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
