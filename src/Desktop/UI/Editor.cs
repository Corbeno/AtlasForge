using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using static AtlasForge.Theme;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

enum Tool
{
    Select,
    Point,
    Way,
    Area,
}

partial class Editor : Window
{
    public readonly MapRenderer Map = new();
    public Document Doc = new();
    readonly Overlay overlay;
    readonly Downloader loader;
    internal readonly Overview Tiles;
    readonly Border toolbar;
    readonly Border overviewBar;
    readonly Grid editPane;
    readonly ScrollViewer overviewPane;
    readonly ScrollViewer inspectorScroll;
    readonly TextBlock location = T("", UiMetrics.SectionFont, Mint, true);
    readonly Button resume;
    readonly Button backToEdit;
    (Point Center, double Zoom)? previousView;
    string? viewPath = Program.Args.Contains("--smoke") ? null : MapView.FilePath;
    MapView? pendingView;
    long saveAfter;
    bool started;
    bool local;
    Camera Cam => Map.Camera;
    readonly StackPanel inspector = Col(14);
    readonly TextBlock status = T("Starting…", UiMetrics.SmallFont, Mint);
    readonly TextBlock stats = T("", UiMetrics.SmallFont, Muted);
    readonly TextBlock zoom = T("", UiMetrics.SmallFont, Text, true);
    readonly TextBlock coords = T("", UiMetrics.SmallFont, Muted);
    readonly TextBlock gpu = T("GPU", UiMetrics.SmallFont, Muted);
    readonly TextBlock hint = T("", UiMetrics.SmallFont, Text, true);
    readonly TextBlock changes = T("", UiMetrics.SmallFont, Mint, true);
    readonly TextBox search = Field("Latitude, longitude or loaded name");
    readonly Button[] modes = new Button[4];
    readonly Button undo;
    readonly Button redo;
    readonly Button live;
    readonly Button finish;
    readonly Border hintBox;
    readonly DispatcherTimer timer = new()
    {
        Interval = TimeSpan.FromMilliseconds(UiMetrics.StatusIntervalMs),
    };
    string documentName = "Live map";
    bool closing;
    bool busy;
    bool snap = true;

    public Editor()
    {
        Width = UiMetrics.InitialWidth;
        Height = UiMetrics.InitialHeight;
        MinWidth = UiMetrics.MinWindowWidth;
        MinHeight = UiMetrics.MinWindowHeight;
        Background = Base;
        Foreground = Palette.Text;
        FontSize = UiMetrics.BodyFont;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        loader = new(Cam, Integrate, Status);
        Tiles = new(Cam, Redraw, Status);
        imagery = new(Map.RequestNextFrameRendering, text => imageryStatus.Text = text);
        Map.Imagery = imagery;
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
        void Redraw() => overlay?.InvalidateVisual();
        Map.Log = Program.Log;
        Map.Status = Status;
        Map.Updated = () =>
        {
            overlay.InvalidateVisual();
            ToolTip.SetTip(gpu, Map.Device);
        };
        undo = Btn("", () => History(false), "undo", "Undo   Ctrl+Z", flat: true);
        redo = Btn("", () => History(true), "redo", "Redo   Ctrl+Y", flat: true);
        live = Btn("", ToggleLive, tip: "Pause or resume map tiles and editable data");
        var logo = Row(8, Icon("brand", Mint, 27), T("AtlasForge", UiMetrics.TitleFont, Palette.Text, true));
        logo.Margin = new(0, 0, 15, 0);
        var left = Row(
            4,
            logo,
            Rule(true),
            Btn("Open", () => Open(), "open", "Open OSM XML   Ctrl+O", flat: true),
            Btn("Save", () => Save(false), "save", "Save as .osm   Ctrl+S", flat: true),
            Btn("Export", () => Save(true), "export", "Export .osc changes   Ctrl+Shift+S", flat: true),
            Rule(true),
            undo,
            redo
        );
        var right = Row(8, live, Btn("", Help, "help", "Keyboard shortcuts   F1", flat: true));
        right.Margin = new(14, 0, 0, 0);
        var find = Columns("*,Auto", search, Btn("", Go, "go", "Go to location"));
        find.MaxWidth = 415;
        find.Margin = new(20, 0, 0, 0);
        find.VerticalAlignment = VerticalAlignment.Center;
        search.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                e.Handled = true;
                Go();
            }
        };
        var header = new Border
        {
            Padding = new(17, 11),
            Background = Palette.Panel,
            BorderBrush = Edge,
            BorderThickness = new(0, 0, 0, 1),
            Child = Columns("Auto,*,Auto", left, find, right),
        };
        var mapArea = new Grid { ClipToBounds = true, Background = Base };
        mapArea.Children.Add(Map);
        mapArea.Children.Add(overlay);
        var tools = Row(3);
        for (int i = 0; i < 4; i++)
        {
            var tool = (Tool)i;
            modes[i] = Btn(
                tool.ToString(),
                () => SetMode(tool),
                tool.ToString().ToLowerInvariant(),
                new[] { "Select or drag   S", "Add point   N", "Draw way   W", "Draw area   A" }[i],
                flat: true
            );
            tools.Children.Add(modes[i]);
        }
        toolbar = Card(tools, Palette.Panel, 5);
        toolbar.HorizontalAlignment = HorizontalAlignment.Center;
        toolbar.VerticalAlignment = VerticalAlignment.Top;
        toolbar.Margin = new(0, 16);
        mapArea.Children.Add(toolbar);
        overviewBar = Card(
            Row(
                10,
                Icon("globe", Mint),
                T("Overview", UiMetrics.BodyFont, Palette.Text, true),
                Btn("Edit at center", EditCenter, "select", "Zoom to editing detail  ·  Enter", true)
            ),
            Palette.Panel,
            6
        );
        overviewBar.IsVisible = false;
        overviewBar.HorizontalAlignment = HorizontalAlignment.Center;
        overviewBar.VerticalAlignment = VerticalAlignment.Top;
        overviewBar.Margin = new(0, 16);
        mapArea.Children.Add(overviewBar);
        var nav = Card(
            Col(
                2,
                Btn("", () => Zoom(1), "plus", "Zoom in", flat: true),
                Btn("", () => Zoom(-1), "minus", "Zoom out", flat: true),
                Rule(),
                Btn("", WorldMap, "globe", "World map   G", flat: true),
                Btn("", Fit, "fit", "Fit loaded data   F", flat: true)
            ),
            Palette.Panel,
            3
        );
        nav.HorizontalAlignment = HorizontalAlignment.Right;
        nav.VerticalAlignment = VerticalAlignment.Top;
        nav.Margin = new(14, 16);
        mapArea.Children.Add(nav);
        finish = Btn("Finish", Finish, "check", "Enter", true);
        hintBox = Card(
            Row(9, hint, finish, Btn("", () => SetMode(Tool.Select), "close", "Cancel   Esc", flat: true)),
            Palette.Panel,
            6
        );
        hintBox.HorizontalAlignment = HorizontalAlignment.Center;
        hintBox.VerticalAlignment = VerticalAlignment.Bottom;
        hintBox.Margin = new(0, 0, 0, 46);
        mapArea.Children.Add(hintBox);
        var credit = Card(
            Col(2, T("© OpenStreetMap contributors  ·  ODbL", UiMetrics.CaptionFont, Muted), imageryCredit),
            Palette.Panel,
            5,
            5
        );
        credit.HorizontalAlignment = HorizontalAlignment.Right;
        credit.VerticalAlignment = VerticalAlignment.Bottom;
        credit.Margin = new(12);
        ToolTip.SetTip(credit, "https://www.openstreetmap.org/copyright");
        mapArea.Children.Add(credit);
#if DEBUG
        // Keep compiler errors visible even while live map downloads update the status bar.
        var diagnostic = Note("");
        diagnostic.Foreground = Warn;
        diagnostic.MaxLines = 5;
        var shaderBanner = Card(diagnostic, Palette.Panel, 12);
        shaderBanner.Margin = new(20, 78, 76, 0);
        shaderBanner.VerticalAlignment = VerticalAlignment.Top;
        shaderBanner.IsVisible = false;
        mapArea.Children.Add(shaderBanner);
        Map.ShaderReloaded += error =>
        {
            shaderBanner.IsVisible = error != null;
            diagnostic.Text = error == null ? "" : "Shader error · " + error;
            ToolTip.SetTip(shaderBanner, error);
        };
#endif
        var pane = new Grid { RowDefinitions = new("Auto,*,Auto") };
        var title = Columns("*,Auto", T("Inspector", 17, Palette.Text, true), changes);
        title.Margin = new(17, 18, 17, 12);
        pane.Children.Add(title);
        inspector.Margin = new(17, 6, 17, 18);
        inspectorScroll = new ScrollViewer
        {
            Content = inspector,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
        Grid.SetRow(inspectorScroll, 1);
        pane.Children.Add(inspectorScroll);
        schemaButton = Btn(
            "Check for updates",
            ManagePresets,
            tip: "Check iD presets and the Name Suggestion Index",
            flat: true
        );
        schemaButton.IsEnabled = false;
        var footer = Col(
            4,
            Rule(),
            Columns("*,Auto", schemaVersion, schemaButton),
            Section("Display & editing"),
            Row(9, Check("Labels", true, v =>
                {
                    overlay.Names = v;
                    overlay.InvalidateVisual();
                }), Check("Nodes", true, v =>
                {
                    Map.Nodes = v;
                    Map.RequestNextFrameRendering();
                }), Check("Snap", true, v => snap = v)),
            ImageryControls()
        );
        footer.Margin = new(16, 4, 16, 8);
        Grid.SetRow(footer, 2);
        pane.Children.Add(footer);
        editPane = pane;
        resume = Btn("Resume live data", ToggleLive, "globe", accent: true);
        backToEdit = Btn("Return to last view", ReturnToEdit, "undo");
        var guide = Col(
            16,
            T("Map overview", 17, Palette.Text, true),
            Card(Col(9, Section("Map center"), location, backToEdit), Base, 15),
            resume,
            Section("Explore"),
            Columns(
                "*,Auto",
                T("Zoom in", UiMetrics.BodyFont, Muted),
                T("Double-click", UiMetrics.SmallFont, Palette.Text, true)
            ),
            Columns(
                "*,Auto",
                T("Jump to edit", UiMetrics.BodyFont, Muted),
                T("Shift + double-click", UiMetrics.SmallFont, Palette.Text, true)
            ),
            Columns(
                "*,Auto",
                T("World map", UiMetrics.BodyFont, Muted),
                T("G", UiMetrics.SmallFont, Palette.Text, true)
            ),
            Columns(
                "*,Auto",
                T("Fit workspace", UiMetrics.BodyFont, Muted),
                T("F", UiMetrics.SmallFont, Palette.Text, true)
            ),
            Rule(),
            Section("Map data"),
            Note(
                $"Scroll to zoom around the pointer. At zoom {Camera.EditingZoom}, AtlasForge switches from map tiles to editable features. Your edits stay in this workspace."
            ),
            Note("For a precise location, enter latitude and longitude in the search box.")
        );
        guide.Margin = new(17, 18);
        overviewPane = new ScrollViewer { Content = guide, IsVisible = false };
        var panes = new Grid();
        panes.Children.Add(editPane);
        panes.Children.Add(overviewPane);
        var sidebar = new Border
        {
            Background = Palette.Panel,
            BorderBrush = Edge,
            BorderThickness = new(1, 0, 0, 0),
            Child = panes,
        };
        var splitter = new GridSplitter
        {
            ResizeDirection = GridResizeDirection.Columns,
            Background = Edge,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        ToolTip.SetTip(splitter, "Drag to resize inspector");
        var body = Columns("*,4,366", mapArea, splitter, sidebar);
        body.ColumnDefinitions[0].MinWidth = 620;
        body.ColumnDefinitions[2].MinWidth = 318;
        var bottom = new Border
        {
            Padding = new(15, 7),
            Background = Base,
            Child = Columns("*,Auto", status, Row(12, stats, Rule(true), gpu, Rule(true), coords, zoom)),
        };
        var root = new Grid { RowDefinitions = new("60,*,36") };
        Grid.SetRow(body, 1);
        Grid.SetRow(bottom, 2);
        root.Children.Add(header);
        root.Children.Add(body);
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
            dragOffset = null;
            panning = false;
            Drag = null;
            overlay.InvalidateVisual();
        };
        overlay.PointerWheelChanged += (_, e) =>
        {
            if (dragOffset.HasValue)
                return;
            Cam.ZoomAt(e.GetPosition(overlay), e.Delta.Y * MapDefaults.WheelStep);
            View();
            e.Handled = true;
        };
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
            else
                loader.Reset(false);
        };
        Closed += (_, _) =>
        {
            timer.Stop();
            SaveView();
            loader.Reset(false);
            Tiles.Dispose();
            imagery.Dispose();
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
            timer.Start();
            SetMode(Tool.Select);
            LoadCatalog();
            if (Program.Args.FirstOrDefault() is string arg && File.Exists(arg))
            {
                loader.Reset(false);
                View(false);
                Load(arg);
            }
            else
                StartMap(Program.Args.Contains("--world"));
        };
    }

    CheckBox Check(string title, bool value, Action<bool> update)
    {
        var c = new CheckBox
        {
            Content = title,
            IsChecked = value,
            FontSize = 12,
            Padding = new(4, 0),
            MinWidth = 0,
        };
        if (title == "Nodes")
            ToolTip.SetTip(c, $"Show untagged vertices from zoom {RenderMetrics.VertexZoom}");
        c.IsCheckedChanged += (_, _) => update(c.IsChecked == true);
        return c;
    }

    async Task Integrate(List<Feature> items, CancellationToken token)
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
    }

    void Counts()
    {
        stats.Text = $"{Doc.Index.Shapes.Count:N0} objects";
        changes.Text = Doc.Changes == 0 ? "No changes" : $"{Doc.Changes:N0} changed";
        Title = $"{(Doc.Dirty ? "* " : "")}{documentName}  —  AtlasForge";
        undo.IsEnabled = Doc.Undo.Count > 0;
        redo.IsEnabled = Doc.Redo.Count > 0;
    }

    void Status(string message)
    {
        status.Text = message;
        ToolTip.SetTip(status, message);
        live.Content = Row(
            7,
            Icon("globe", loader.Live ? Mint : Muted),
            T(loader.Live ? "Live data" : "Paused", 13, loader.Live ? Mint : Muted, true)
        );
        status.Foreground = message.StartsWith("Paused ·") ? Warn : Mint;
    }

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

    void SaveView()
    {
        if (pendingView == null || viewPath == null)
            return;
        if (!pendingView.Save(viewPath))
            Status("Could not save the startup location");
        pendingView = null;
    }

    void View(bool remember = true)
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
        bool browse = Cam.UseTiles(local);
        if (browse != Cam.Overview)
        {
            Cam.Overview = browse;
            Hover = null;
            Drag = null;
            panning = false;
            toolbar.IsVisible = !browse;
            overviewBar.IsVisible = browse;
            editPane.IsVisible = !browse;
            overviewPane.IsVisible = browse;
            overlay.Cursor = new(
                browse ? StandardCursorType.Hand
                : Mode == Tool.Select ? StandardCursorType.Arrow
                : StandardCursorType.Cross
            );
            RefreshHint();
            if (!loader.Live)
                Status("Downloads paused");
        }
        if (browse)
        {
            location.Text = Mercator.Format(Cam.Center);
            backToEdit.IsVisible = previousView.HasValue;
            resume.IsVisible = !loader.Live;
        }
        else if (Cam.Zoom >= Camera.EditingZoom)
            previousView = (Cam.Center, Cam.Zoom);
        Tiles.Change(browse, loader.Live);
        UpdateImagery();
        Map.RequestNextFrameRendering();
        overlay.InvalidateVisual();
        zoom.Text = $"Z {Cam.Zoom:F1}";
        coords.Text = Mercator.Format(Cam.Center);
        loader.ViewChanged();
    }

    void ToggleLive()
    {
        localImagery = false;
        local = false;
        loader.Live = !loader.Live;
        Status(loader.Live ? "Live data enabled" : "Downloads paused");
        View();
    }

    void WorldMap()
    {
        localImagery = false;
        local = false;
        Cam.Zoom = Cam.WorldZoom;
        Cam.Center = new(Mercator.World / 2, Mercator.World / 2);
        View();
        overlay.Focus();
    }

    void ReturnToEdit()
    {
        if (previousView is not { } saved)
            return;
        Cam.Center = saved.Center;
        Cam.Zoom = saved.Zoom;
        View();
        overlay.Focus();
    }

    void EditCenter()
    {
        Cam.Zoom = MapDefaults.DetailZoom;
        View();
        overlay.Focus();
    }

    void Zoom(double delta)
    {
        Cam.ZoomAt(new Point(Cam.Size.Width / 2, Cam.Size.Height / 2), delta);
        View();
    }

    void Fit()
    {
        if (Doc.Index.Shapes.Count == 0)
        {
            Status("No data to fit");
            return;
        }
        var extent = Shape.Extent(
            Doc.Items.Values.Where(f => f.Key.Type == Kind.Node).Select(f => f.Position)
        );
        Cam.Center = extent.Center;
        local = !loader.Live;
        Cam.Zoom = Math.Clamp(
            MapDefaults.ReferenceZoom
                + Math.Log2(
                    MapDefaults.FitPaddingFactor
                        * Math.Min(
                            Cam.Size.Width / Math.Max(0.01, extent.Width),
                            Cam.Size.Height / Math.Max(0.01, extent.Height)
                        )
                ),
            Cam.WorldZoom,
            MapDefaults.MaxFitZoom
        );
        View();
    }

    void Go()
    {
        if (!ApplyTags())
            return;
        var q = search.Text?.Trim() ?? "";
        if (q == "")
            return;
        var parts = q.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (
            parts.Length == 2
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)
            && Math.Abs(lat) <= 85.05113
            && Math.Abs(lon) <= 180
        )
        {
            Cam.Center = Mercator.Clamp(Mercator.Project(lat, lon));
            Cam.Zoom = Math.Max(MapDefaults.DetailZoom, Cam.Zoom);
            if (!loader.Live)
                Status("Downloads paused · enable Live data to fetch this view");
        }
        else
        {
            var match = Doc
                .Index.Shapes.Values.Where(s =>
                    s.Data.Get("name").Contains(q, StringComparison.OrdinalIgnoreCase)
                    || s.Data.Key.ToString().Equals(q, StringComparison.OrdinalIgnoreCase)
                )
                .MinBy(s => s.Data.Get("name").Length);
            if (match == null)
            {
                Status("No match in loaded data. Try latitude, longitude.");
                return;
            }
            Cam.Center = match.Box.Center;
            Cam.Zoom = Math.Max(18, Cam.Zoom);
            SetMode(Tool.Select);
            Select(match.Data.Key);
        }
        View();
        overlay.Focus();
    }
}
