using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AtlasForge;

partial class SmokeEditor(PluginStore? supplied = null) : Editor(supplied)
{
    Downloader Downloads => Required<LivePlugin>().Downloads;
    Overview Tiles => Required<LivePlugin>().Tiles;

    (bool, bool, bool) ReadPreferences()
    {
        var saved = new PluginPreferences(Preferences.Path);
        return (saved.Get("Labels", true), saved.Get("Nodes", true), saved.Get("Snap", true));
    }

    T Required<T>()
        where T : class =>
        FindPlugin<T>() ?? throw new InvalidOperationException($"Missing plugin {typeof(T).Name}");

    /// <summary>Runs the offscreen diagnostic checks. Reserved for the AtlasForge test runner.</summary>
    public Window RunSmoke()
    {
        Width = 1440;
        Height = 900;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        ShowActivated = false;
        Position = new(-7000, -7000);
        Downloads.Live = false;
#if DEBUG
        if (Program.Args.Contains("--shaders"))
        {
            PrepareShaderTest();
            return this;
        }
#endif
        if (Program.Args.Contains("--startup"))
        {
            Opened += ExerciseStartup;
            return this;
        }
        if (Program.Args.Contains("--world"))
        {
            Downloads.Live = !Program.Args.Contains("--offline");
            Opened += (_, _) =>
            {
                var watch = Stopwatch.StartNew();
                DispatcherTimer.Run(
                    () =>
                    {
                        if (Tiles.Total > 0 && Tiles.Ready == Tiles.Total || watch.Elapsed.TotalSeconds > 20)
                        {
                            Program.Log(
                                $"Overview {Tiles.Ready}/{Tiles.Total} at {Camera.Zoom:F2} in {watch.ElapsedMilliseconds} ms"
                            );
                            using var image = new RenderTargetBitmap(
                                new((int)ClientSize.Width, (int)ClientSize.Height)
                            );
                            image.Render((Control)Content!);
                            image.Save("world.png");
                            closing = true;
                            Close();
                            return false;
                        }
                        return true;
                    },
                    TimeSpan.FromMilliseconds(250)
                );
            };
            return this;
        }
        bool stress = Program.Args.Contains("--stress");
        bool online = Program.Args.Contains("--live");
        var times = new List<double>();
        var frameTimes = new List<double>();
        long last = 0;
        Opened += (_, _) =>
        {
            var d = new Document();
            var sw = Stopwatch.StartNew();
            Camera.Zoom = 17.6;
            if (online)
                Camera.Center = Mercator.Project(48.8583, 2.2945);
            else
                d.Merge(Synthetic(stress ? 160 : 32));
            Program.Log($"Loaded and indexed {d.Items.Count:N0} objects in {sw.ElapsedMilliseconds} ms");
            sw.Restart();
            Replace(d, online ? "Live map" : "Benchmark", online);
            if (Program.Args.Contains("--imagery"))
            {
                Required<ImageryPlugin>().backgrounds.Select(ImageryPlugin.BackgroundMap.Satellite);
                Required<ImageryPlugin>().SetOffset(new(1, -2));
            }
            if (Program.Args.Contains("--detail"))
            {
                Camera.Zoom = 18.4;
                View();
            }
            if (Program.Args.Contains("--wide"))
            {
                Camera.Zoom = Camera.EditingZoom;
                View();
            }
            Map.Updated += () =>
            {
                if (Map.Scene.Count > 0)
                    Program.Log($"Meshes ready in {sw.ElapsedMilliseconds} ms");
            };
            DispatcherTimer.RunOnce(
                () =>
                {
                    throw new TimeoutException(
                        $"Smoke timed out after loading {Downloads.Loaded.Count} tiles. {Downloads.Error}"
                    );
                },
                TimeSpan.FromSeconds(35)
            );
        };
        Map.FrameTest = (w, h, error, capture) =>
        {
            if (error != 0)
            {
                Map.FrameTest = null;
                Dispatcher.UIThread.Post(() => throw new InvalidOperationException($"OpenGL error {error}"));
                return;
            }
            if (
                Required<ImageryPlugin>().showImagery
                && (
                    Required<ImageryPlugin>().imagery.Total == 0
                    || Required<ImageryPlugin>().imagery.Ready < Required<ImageryPlugin>().imagery.Total
                )
            )
                return;
            if (Map.Draws == 0 || online && Downloads.Loaded.Count < 4)
                return;
            if (online && Downloads.Live)
            {
                if (Required<ImageryPlugin>().showImagery)
                    Program.Log(
                        $"Imagery {Required<ImageryPlugin>().imagery.Ready}/{Required<ImageryPlugin>().imagery.Total}"
                    );
                Run("Live");
                Program.Log($"Live · {Downloads.Loaded.Count} tiles, {Doc.Items.Count} features");
            }
            var now = Stopwatch.GetTimestamp();
            if (last != 0)
            {
                times.Add(Stopwatch.GetElapsedTime(Map.FrameStart, now).TotalMilliseconds);
                frameTimes.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
            }
            last = now;
            if (times.Count < 100)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!Required<ImageryPlugin>().showImagery)
                        Camera.Center += new Point(Math.Sin(times.Count * 0.1) * 1.5, 0.2);
                    View();
                });
                return;
            }
            times.Sort();
            frameTimes.Sort();
            Program.Log(
                $"Frame {w}x{h} {Map.Draws} draws, {Map.Visible} chunks, GL error {error}, map p50/p95 {times[50]:F2}/{times[95]:F2} ms, frame intervals {frameTimes[50]:F2}/{frameTimes[95]:F2} ms"
            );
            var pixels = capture();
            Map.FrameTest = null;
            Dispatcher.UIThread.Post(() =>
            {
                var bitmap = new WriteableBitmap(
                    new PixelSize(w, h),
                    new Vector(96, 96),
                    Avalonia.Platform.PixelFormat.Rgba8888,
                    AlphaFormat.Opaque
                );
                using (var fb = bitmap.Lock())
                    for (int y = 0; y < h; y++)
                        System.Runtime.InteropServices.Marshal.Copy(
                            pixels,
                            (h - y - 1) * w * 4,
                            fb.Address + fb.RowBytes * y,
                            w * 4
                        );
                var area = (Grid)Map.Parent!;
                area.Children.Insert(
                    1,
                    new Image
                    {
                        Source = bitmap,
                        Stretch = Avalonia.Media.Stretch.Fill,
                        IsHitTestVisible = false,
                    }
                );
                DispatcherTimer.RunOnce(
                    async () =>
                    {
                        using var screen = new RenderTargetBitmap(
                            new((int)ClientSize.Width, (int)ClientSize.Height)
                        );
                        screen.Render((Control)Content!);
                        screen.Save("preview.png");
                        Program.Log(
                            $"Screenshot {ClientSize}, pointer hit: {this.InputHitTest(new Point(400, 400))?.GetType().Name}"
                        );
                        if (!online)
                        {
                            await ExerciseLocalSearch();
                            if (!stress)
                                await Exercise();
                        }
                        if (Program.Args.Contains("--presets"))
                        {
                            ExercisePresets();
                            return;
                        }
                        closing = true;
                        Close();
                    },
                    TimeSpan.FromMilliseconds(350)
                );
            });
        };
        return this;
    }

    /// <summary>Checks automatic search without sending queries to the public service.</summary>
    async Task ExerciseSearch()
    {
        var requests = new List<string>();
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new SearchDialog(
            (text, _) =>
            {
                requests.Add(text);
                completed.TrySetResult();
                return Task.FromResult<Place[]>([new(text, "United States", "State", default, default)]);
            },
            [],
            default
        )
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = new(-6900, -6900),
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        var closed = dialog.ShowDialog<Place?>(this);
        dialog.UpdateLayout();
        var field = dialog.GetVisualDescendants().OfType<TextBox>().Single();
        field.Text = "Kan";
        field.Text = "Kansas";
        if (requests.Count != 0)
            throw new Exception("Search fired before typing stopped.");
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(4));
        if (requests is not ["Kansas"])
            throw new Exception("Expected one search for the final text.");
        dialog.Close();
        await closed;
        Program.Log("Debounced place search passed.");
    }

    /// <summary>Checks shortcut conflicts, saving and reset using a temporary file.</summary>
    async Task ExerciseKeybinds()
    {
        var point = GetShortcut("Point")!;
        var original = Required<ShortcutsPlugin>().keybindPath;
        Required<ShortcutsPlugin>().keybindPath = Path.GetTempFileName();
        try
        {
            foreach (var reset in new[] { false, true })
            {
                var dialog = reset
                    ? Required<ShortcutsPlugin>().ShortcutDialog(null, null)
                    : Required<ShortcutsPlugin>().ShortcutDialog(point, 0);
                dialog.WindowStartupLocation = WindowStartupLocation.Manual;
                dialog.Position = new(-6900, -6900);
                dialog.ShowInTaskbar = dialog.ShowActivated = false;
                var result = dialog.ShowDialog<bool>(this);
                dialog.UpdateLayout();
                var save = dialog.GetVisualDescendants().OfType<Button>().Last();
                if (!reset)
                {
                    void PressKey(Avalonia.Input.Key key) =>
                        save.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = key });
                    PressKey(Avalonia.Input.Key.W);
                    if (save.IsEnabled)
                        throw new Exception("Conflicting shortcut allowed");
                    PressKey(Avalonia.Input.Key.J);
                }
                if (!save.IsEnabled)
                    throw new Exception("Valid shortcut blocked");
                save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                if (
                    !await result
                    || !Required<ShortcutsPlugin>().store.Load(Required<ShortcutsPlugin>().keybindPath)
                    || point.Keys != (reset ? "1 / N" : "J / N")
                )
                    throw new Exception("Shortcut persistence failed");
                if (ToolTip.GetTip(Required<EditingPlugin>().modes[1]) as string != point.Tip)
                    throw new Exception("Shortcut tooltip did not refresh");
            }
            Program.Log("Keybind conflict, change, reload and reset passed.");
        }
        finally
        {
            File.Delete(Required<ShortcutsPlugin>().keybindPath);
            Required<ShortcutsPlugin>().keybindPath = original;
        }
    }

    static void ExerciseImageryCache()
    {
        using var layer = new ImageryLayer(() => { }, _ => { });
        var first = new Raster(16, 100, 100);
        var camera = new Camera
        {
            Zoom = 16,
            Size = new(256, 256),
            Center = first.Bounds.Center,
        };
        layer.Update(camera, true, false, default);
        var original = new RenderTargetBitmap(new(256, 256));
        layer.Store(first, original);
        camera.Center = new Raster(16, 101, 100).Bounds.Center;
        layer.Update(camera, true, false, default);
        // Simulate past downloads without network access or full-size textures.
        for (int i = 0; i < RenderMetrics.TileCacheSize; i++)
            layer.Store(new Raster(16, 200 + i, 100), new RenderTargetBitmap(new(1, 1)));
        camera.Center = first.Bounds.Center;
        layer.Update(camera, true, false, default);
        if (
            layer.Ready != 1
            || layer.Images[first] != original
            || layer.Images.Count > RenderMetrics.TileCacheSize + 1
        )
            throw new Exception("Panning back lost cached imagery or exceeded the cache budget.");
        Program.Log("Offline imagery reuse after panning passed.");
    }

    /// <summary>Checks map display choices, imagery alignment and filtering.</summary>
    async Task ExerciseViewMenu()
    {
        var sample = new ViewChoices<int>(
            "Imagery",
            0,
            Enumerable.Range(0, 20).Select(i => (i, $"Source {i}", $"Provider {i}", "layers")).ToArray()
        );
        var filter = sample.Children.OfType<TextBox>().Single();
        filter.Text = "provider 17";
        var matches = sample.Children.OfType<Button>().Where(b => b.IsVisible).ToArray();
        if (matches.Length != 1 || sample.Selected != 0)
            throw new Exception("Filtering changed imagery or failed to narrow the choices");
        matches[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        filter.Text = "";
        if (sample.Selected != 17 || sample.Children.OfType<Button>().Any(b => !b.IsVisible))
            throw new Exception("Clearing the imagery filter lost the selection");

        if (IsLocal || Downloads.Live || Camera.Overview)
            return;
        var canvas = Map.Bounds;
        var openIn = this.GetVisualDescendants()
            .OfType<Button>()
            .Single(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Open in"));
        if (openIn.Flyout is not MenuFlyout sites)
            throw new Exception("Missing Open in menu");
        sites.ShowAt(openIn);
        await Task.Delay(100);
        if (!sites.IsOpen || sites.Items.Count != 3)
            throw new Exception("Open in did not show the web maps");
        sites.Hide();
        viewMenu.ShowAt(ViewButton);
        await Task.Delay(100);
        if (!viewMenu.IsOpen || !Required<ImageryPlugin>().backgrounds.IsEffectivelyVisible)
            throw new Exception("View menu did not open");
        var content = (Control)viewMenu.Content!;
        var toggles = content.GetVisualDescendants().OfType<CheckBox>().ToArray();
        var labels = toggles.Single(c => c.Content as string == "Labels");
        var nodes = toggles.Single(c => c.Content as string == "Nodes");
        labels.IsChecked = false;
        if (Required<DisplayPlugin>().labelsLayer.Names || !Required<DisplayPlugin>().Nodes)
            throw new Exception("Labels should only hide map text");
        nodes.IsChecked = false;
        if (Required<DisplayPlugin>().Nodes || !Preferences.Get("Snap", true))
            throw new Exception("Hiding nodes should preserve snapping");
        if (ReadPreferences() != (false, false, true))
            throw new Exception("Display toggles were not saved");
        var options = Required<ImageryPlugin>().backgrounds.Children.OfType<Button>().ToArray();
        ImageryPlugin.BackgroundMap ReloadBackground() =>
            ImageryPlugin.SavedBackground(new PluginPreferences(Preferences.Path));
        options.Last().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (ReloadBackground() != ImageryPlugin.BackgroundMap.Satellite)
            throw new Exception("Satellite selection was not saved");
        await Task.Delay(100);
        if (
            !Required<ImageryPlugin>().imagery.Active
            || !Required<ImageryPlugin>().offsetReadout.IsEffectivelyVisible
            || Map.Bounds != canvas
        )
            throw new Exception("Satellite view or alignment failed");
        using (var image = new RenderTargetBitmap(new((int)content.Bounds.Width, (int)content.Bounds.Height)))
        {
            image.Render(content);
            image.Save("views.png");
        }
        viewMenu.Hide();
        viewMenu.ShowAt(ViewButton);
        await Task.Delay(100);
        if (!Required<ImageryPlugin>().showImagery || !viewMenu.IsOpen)
            throw new Exception("Reopening View lost the satellite selection");
        if (
            labels.IsChecked != false
            || nodes.IsChecked != false
            || Required<DisplayPlugin>().labelsLayer.Names
            || Required<DisplayPlugin>().Nodes
        )
            throw new Exception("Reopening View lost map display settings");
        labels.IsChecked = nodes.IsChecked = true;
        if (!Required<DisplayPlugin>().labelsLayer.Names || !Required<DisplayPlugin>().Nodes)
            throw new Exception("Restoring labels and nodes failed");
        var zoom = Camera.Zoom;
        var center = Camera.Center;
        Camera.Zoom = 6;
        View(remember: false);
        var satellite = Required<ImageryPlugin>().imagery;
        var network = !Program.Args.Contains("--offline");
        if (
            !Camera.Overview
            || Downloads.Live
            || satellite.Active
            || Tiles.Total == 0
            || Tiles.Online != network
        )
            throw new Exception("Paused overview did not restore OSM tiles.");
        Camera.Zoom = zoom;
        Camera.Center = center;
        View(remember: false);
        if (
            Camera.Overview
            || Downloads.Live
            || !satellite.Active
            || satellite.Total == 0
            || satellite.Online != network
        )
            throw new Exception("Paused detail view did not restore satellite imagery.");
        options.First().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (ReloadBackground() != ImageryPlugin.BackgroundMap.MapOnly)
            throw new Exception("Map only selection was not saved");
        if (
            Required<ImageryPlugin>().imagery.Active
            || Required<ImageryPlugin>().imageryCredit.IsVisible
            || Required<ImageryPlugin>().offsetReadout.IsEffectivelyVisible
        )
            throw new Exception("Map only did not hide imagery and alignment");
        viewMenu.Hide();
        Program.Log("View menu, imagery selection and filtering passed.");
    }

    sealed class ToolProbe : IAtlasPlugin, IEditorTool, IPluginLifecycle, IMapLayer
    {
        public readonly List<string> Calls = [];
        public bool Initialized;

        public async Task InitializeAsync(Editor editor, CancellationToken token)
        {
            await Task.Yield();
            Dispatcher.UIThread.VerifyAccess();
            Initialized = true;
        }

        public async Task ShutdownAsync(CancellationToken token)
        {
            await Task.Yield();
            Dispatcher.UIThread.VerifyAccess();
            Initialized = false;
        }

        internal PluginBuilder Builder = null!;
        internal int Resets;

        public void Reset() => Resets++;

        public void Configure(PluginBuilder p)
        {
            Builder = p;
            p.Tool("probe", this, options: new(AllowOverview: true, PreserveSelection: true));
            p.Mode(new("probe.inspect", "Inspect", "Inspect geometry", "home"), session =>
            {
                session.Command("probe.identify", e => e.Select(null));
                session.Control(UiSlot.Tools, Ui.Note("Inspect"));
            });
            p.Mode(new("probe.review", "Review", "Review changes", "home"), session =>
                session.Command("probe.review", e => e.Select(null))
            );
            p.Dock("probe.tab", "Test", DockSide.Left, _ => Ui.Note("Tab"));
            p.ValidationRule("probe.names", (_, f) =>
                f.Get("name") == "" ? [new(f.Key, "Probe names", "Add a name.", false)] : []
            );
            p.Add("probe.status", UiSlot.StatusLeft, _ => Ui.Note("Test status"));
            p.Layer("probe.layer", "Test", this);
            p.FeatureTitle("probe.title", 10, _ => "Probe feature");
            p.ContextMenu("probe.menu", "probe.run", "Run");
        }

        public void Activate(Editor editor) => Calls.Add("activate");

        public void Input(Editor editor, Avalonia.Interactivity.RoutedEventArgs args)
        {
            Calls.Add("input");
            args.Handled = true;
        }

        public void Cancel(Editor editor) => Calls.Add("cancel");

        public void Deactivate(Editor editor) => Calls.Add("exit");
    }

    sealed class FailedSource : IAtlasPlugin, IDataSource
    {
        public bool Online { get; set; }

        public void ViewChanged(Editor editor) { }

        public void Reset() { }

        public void Configure(PluginBuilder p)
        {
            p.DataSource(this);
            p.On(EditorEvent.Starting, _ => throw new InvalidOperationException("Expected startup failure"));
        }
    }

    /// <summary>Checks the base window, plugin restart prompt and saved preferences.</summary>
    async Task ExerciseSettings()
    {
        var scratch = Directory.CreateTempSubdirectory("AtlasForge-plugins-");
        PluginStore Isolated()
        {
            if (!Program.Args.Contains("--imports"))
                return new PluginStore(scratch.FullName, defaultsOnly: true);
            var isolated = new PluginStore(scratch.FullName, defaultsOnly: true, includeBundled: false);
            foreach (var entry in store.Entries)
                isolated.Entries.Add(
                    new PluginEntry(entry.Id, entry.Name, entry.Create, entry.StateKey)
                    {
                        Manifest = entry.Manifest,
                        AssemblyName = entry.AssemblyName,
                        Assembly = entry.Assembly,
                    }
                );
            return isolated;
        }
        foreach (var id in Isolated().Entries.Select(entry => entry.Id))
        {
            var isolated = Isolated();
            var required = isolated
                .Entries.Single(e => e.Id == id)
                .Manifest.Dependencies.Where(d => !d.Optional)
                .Select(d => d.Id)
                .ToHashSet();
            foreach (var entry in isolated.Entries)
                entry.Enabled = entry.Id == id || required.Contains(entry.Id);
            var window = new SmokeEditor(isolated)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Position = new(-7100, -7100),
            };
            if (id == "live")
                window.Downloads.Live = false;
            window.Show();
            try
            {
                var node = window.Doc.Node(window.Camera.Center);
                window.Commit([node], node.Key);
                window.Select(null);
                if (id == "validation")
                {
                    window.Run("validation.toggle");
                    window.UpdateLayout();
                    var review = window.GetVisualDescendants().OfType<TabControl>().Single(t => t.IsVisible);
                    if (review.TranslatePoint(default, window.Surface)?.X >= 0 || window.SidePanel != null)
                        throw new Exception("Validation did not open left of the map");
                    var column = ((Grid)review.Parent!).ColumnDefinitions[Grid.GetColumn(review)];
                    var initialWidth = column.Width;
                    column.Width = new(150);
                    window.UpdateLayout();
                    if (review.Bounds.Width != 280)
                        throw new Exception("Left dock did not stop at its minimum width");
                    column.Width = initialWidth;
                    window.UpdateLayout();
                    var group = review.GetVisualDescendants().OfType<ValidationPanel.CategoryView>().Single();
                    var rows = group.Rows;
                    if (review.ItemsPanelRoot?.IsVisible != false)
                        throw new Exception("Unexpected single dock header");
                    if (!rows.IsVisible || rows.ItemCount != 1)
                        throw new Exception("New untagged point was not reported");
                    group.Toggle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    window.Doc.Merge([
                        new Feature(Key.N(42), 1, node.Position + new Point(10, 0), []),
                        new Feature(
                            Key.N(43),
                            1,
                            node.Position + new Point(20, 0),
                            [],
                            new() { ["fixme"] = "survey" }
                        ),
                    ]);
                    if (!await window.RunAsync("validation.scan") || rows.IsVisible)
                        throw new Exception("Validation did not preserve collapsed categories");
                    window.UpdateLayout();
                    if (review.GetVisualDescendants().OfType<ValidationPanel.CategoryView>().Count() != 2)
                        throw new Exception("Validation did not group issues by check");
                    group.Toggle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    if (rows.ItemCount != 2)
                        throw new Exception("Validation missed existing data");
                    window.UpdateLayout();
                    var row = rows.GetVisualDescendants().OfType<Button>().First();
                    row.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    if (window.Selected != node.Key)
                        throw new Exception("Validation did not select the issue");
                    window.Commit(
                        [node with { Tags = new Dictionary<string, string> { ["amenity"] = "bench" } }],
                        node.Key
                    );
                    if (rows.ItemCount != 1)
                        throw new Exception("Fixed issue remained in validation");
                    window.Doc.Merge(
                        Enumerable
                            .Range(100, 500)
                            .Select(i => new Feature(Key.N(i), 1, node.Position + new Point(i, 0), []))
                            .ToArray()
                    );
                    await window.RunAsync("validation.scan");
                    window.UpdateLayout();
                    if (rows.ItemCount != 501 || rows.GetRealizedContainers().Count() >= 501)
                        throw new Exception("Large validation group was not virtualized");
                    rows.ScrollIntoView(500);
                    window.UpdateLayout();
                    if (rows.ContainerFromIndex(500) == null)
                        throw new Exception("Last validation issue was not reachable");
                    Program.Log(
                        "Validation grouping, collapse, scan, selection, correction and scrolling passed."
                    );
                }
                if (id == "changes")
                {
                    window.Commit(
                        [
                            window.Doc.Node(window.Camera.Center) with
                            {
                                Tags = new Dictionary<string, string>() { ["name"] = "Cafe" },
                            },
                        ],
                        null
                    );
                    window.UpdateLayout();
                    var open = window
                        .GetVisualDescendants()
                        .OfType<Button>()
                        .Single(b => b.Content is TextBlock { Text: "Changes (2)" });
                    open.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    window.UpdateLayout();
                    var review = window.SidePanel ?? throw new Exception("Missing changes panel");
                    var list = review.GetVisualDescendants().OfType<ListBox>().Single();
                    var layer = window.GetVisualDescendants().OfType<ChangeOverlay>().Single();
                    var cafe = list.GetVisualDescendants()
                        .OfType<Button>()
                        .Single(b =>
                            b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "+ name=Cafe")
                        );
                    var camera = window.Camera;
                    camera.Zoom = 18;
                    camera.Center = node.Position + new Point(0, camera.Size.Height * 0.4 / camera.Scale);
                    window.View();
                    cafe.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    if (
                        list.ItemCount != 2
                        || window.Selected is not { } selected
                        || window.Doc.Find(selected)?.Get("name") != "Cafe"
                        || (list.SelectedItem as Change)?.Feature.Key != selected
                        || layer.ShowAll
                        || Math.Abs(camera.Screen(node.Position).X - layer.Bounds.Width / 2) > 1
                        || Math.Abs(camera.Screen(node.Position).Y - layer.Bounds.Height / 2) > 1
                    )
                        throw new Exception("Change did not center in the visible map");
                    review.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;
                    if (!layer.ShowAll || !layer.IsVisible || layer.IsHitTestVisible)
                        throw new Exception("Map change overlay did not activate");
                    window.Select(node.Key);
                    if ((list.SelectedItem as Change)?.Feature.Key != node.Key)
                        throw new Exception("Changes panel did not follow map selection");
                    camera.Zoom = 18;
                    var center =
                        node.Position
                        + new Point(
                            camera.Size.Width / 2 - layer.Bounds.Width * 0.4,
                            layer.Bounds.Height * 0.1
                        ) / camera.Scale;
                    camera.Center = center;
                    window.View();
                    cafe.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    if (window.Selected != selected || camera.Center != center || camera.Zoom != 18)
                        throw new Exception(
                            "Selecting a central change moved the camera or missed the feature"
                        );
                    var way = window.Doc.Way([node.Key.Id, selected.Id], false);
                    window.Commit([way], way.Key);
                    window.UpdateLayout();
                    if (list.ItemCount != 1)
                        throw new Exception("Expected one collapsed way");
                    void ToggleNodes(string tip)
                    {
                        var button = list.GetVisualDescendants()
                            .OfType<Button>()
                            .Single(b => Equals(ToolTip.GetTip(b), tip));
                        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        window.UpdateLayout();
                    }
                    ToggleNodes("Expand node edits");
                    if (list.ItemCount != 3 || window.Selected != way.Key || camera.Center != center)
                        throw new Exception("Expanding a way should reveal its two nodes without navigating");
                    list.GetVisualDescendants()
                        .OfType<Button>()
                        .Single(b =>
                            b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "+ name=Cafe")
                        )
                        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    if (window.Selected != selected)
                        throw new Exception("Child row did not select the edited node");
                    window.RefreshDocument();
                    window.UpdateLayout();
                    if (list.ItemCount != 3)
                        throw new Exception("Refreshing the document collapsed the way");
                    ToggleNodes("Collapse node edits");
                    if (list.ItemCount != 1 || window.Selected != selected)
                        throw new Exception("Collapsing the way changed the map selection");
                    var revert = list.GetVisualDescendants()
                        .OfType<Button>()
                        .Single(b => Equals(ToolTip.GetTip(b), $"Revert {way.Key} and its node edits"));
                    revert.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    if (list.ItemCount != 0 || window.Doc.Items.Count != 0 || window.Selected != null)
                        throw new Exception("Reverting the way left unsaved features or a stale selection");
                    window.Doc.History(false);
                    window.RefreshDocument();
                    if (list.ItemCount != 1 || window.Doc.Items.Count != 3)
                        throw new Exception("Undo did not restore the grouped edit");
                    Program.Log(
                        "Grouped way expansion, node selection, refresh, collapse, revert and undo passed."
                    );
                    window.MarkSaved(window.Doc.UnsavedChanges.ToArray(), "Saved");
                    if (list.ItemCount != 0)
                        throw new Exception("Saved items remained in the panel");
                    open.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    if (layer.IsVisible || window.SidePanel != null)
                        throw new Exception("Changes panel did not close");
                    Program.Log("Changes panel, tag preview, map focus, overlay toggle and save passed.");
                }
                window.Replace(new Document(), "Isolated", false);
                if (
                    (window.GetService<IBackgroundLayer>() != null) != (id == "imagery")
                    || window.DataSource?.Online == true
                )
                    throw new Exception($"Unexpected layer or network activity with {id} enabled");
                if (isolated.Entries.Single(e => e.Id == id).Error is string error)
                    throw new Exception($"Isolated plugin {id}: {error}");
            }
            finally
            {
                window.Close();
            }
        }
        Program.Log("Each bundled plugin opened independently, handled document changes and closed.");
        var fallback = Isolated();
        foreach (var entry in fallback.Entries)
            entry.Enabled = entry.Id == "live";
        var broken = new PluginEntry("probe.failed", "Failed source", () => new FailedSource());
        fallback.Entries.Add(broken);
        var recovered = new SmokeEditor(fallback);
        try
        {
            if (
                broken.State != PluginState.Failed
                || recovered.DataSource is not LivePlugin { Online: true }
                || recovered.IsLocal
            )
                throw new Exception("Live did not recover after provider startup failed.");
            recovered.Run("Live");
            if (recovered.Downloads.Live)
                throw new Exception("Live fallback did not accept a manual pause.");
        }
        finally
        {
            recovered.Close();
        }
        var configuration = Isolated();
        foreach (var entry in configuration.Entries)
            entry.Enabled = false;
        var dependency = new PluginEntry(
            "probe.library",
            "Probe library",
            () => new ToolProbe(),
            "probe-library-hash"
        );
        var consumer = new PluginEntry(
            "probe.consumer",
            "Probe consumer",
            () => new ToolProbe(),
            "probe-consumer-hash"
        )
        {
            Manifest = new(
                "probe.consumer",
                "Probe consumer",
                new Version(1, 0, 0),
                "",
                "",
                [new Dependency(dependency.Id, ">=1.0.0", false)]
            ),
        };
        var probe = new ToolProbe();
        configuration.Entries.AddRange([
            dependency,
            consumer,
            new PluginEntry("probe", "Tool probe", () => probe),
        ]);
        var shell = new SmokeEditor(configuration)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = new(-7100, -7100),
        };
        shell.Show();
        try
        {
            if (
                shell.Commands.Any(id => id is not ("validation.scan" or "validation.toggle"))
                || shell.DataSource != null
                || shell.sections.Items.Count != 1
                || shell.GetService<IBackgroundLayer>() != null
            )
                throw new Exception("Base window loaded disabled plugins");
            if (!probe.Initialized)
                throw new Exception("Plugin initialization did not complete.");
            if (!shell.ActivateTool("probe"))
                throw new Exception("Cannot activate plugin tool");
            shell.RouteInput(new KeyEventArgs { Key = Avalonia.Input.Key.F7 });
            shell.RouteInput(new KeyEventArgs { Key = Avalonia.Input.Key.Escape });
            if (shell.ActiveTool != "probe")
                throw new Exception("The tool did not control its own Escape handling.");
            shell.CancelTool();
            shell.FinishTool();
            if (
                shell.ActiveTool != null
                || !probe.Calls.SequenceEqual(["activate", "input", "input", "cancel", "exit"])
            )
                throw new Exception("Plugin tool lifecycle failed");
            if (
                !shell.ActivateMode("probe.inspect")
                || !shell.HasCommand("probe.identify")
                || !shell.ActivateMode("probe.review")
                || shell.HasCommand("probe.identify")
                || !shell.ActivateMode(null)
                || shell.HasCommand("probe.review")
            )
                throw new Exception("Mode contributions leaked");
            var pending = shell.AnalyzeAsync(
                (items, _) => items.Count,
                _ => throw new Exception("Published stale analysis")
            );
            shell.Doc.Merge([shell.Doc.Node(shell.Camera.Center)]);
            if (await pending)
                throw new Exception("Stale result accepted");
            var count = 0;
            if (!await shell.AnalyzeAsync((items, _) => items.Count, result => count = result) || count != 1)
                throw new Exception("Analysis failed");
            var key = shell.Doc.Items.Keys.First();
            if (
                shell.Doc.Title(shell.Doc.Find(key)!) != "Probe feature"
                || !shell.SetDockVisible("probe.tab", false)
                || !shell.SetDockVisible("probe.tab", true)
                || !shell.MoveDock("probe.tab", DockSide.Bottom)
            )
                throw new Exception("Title or dock failed");
            if (!await shell.RunAsync("validation.scan"))
                throw new Exception("Custom validation scan failed");
            shell.UpdateLayout();
            bool HasLabel(string label) =>
                shell.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == label);
            if (!HasLabel("Probe names") || !HasLabel("Validation (1)"))
                throw new Exception("Custom validation rule did not run independently");
            shell.Layers.Single().Visible = false;
            if (probe.Resets != 1)
                throw new Exception("Layer hide did not reset");
            bool ran = false;
            using (shell.RegisterControl(probe.Builder, UiSlot.Tools, Ui.Note("Temporary")))
            using (shell.RegisterOverlay(probe.Builder, "probe.transient", 1, (_, _) => { }))
            using (shell.RegisterCommand(probe.Builder, "probe.run", (_, _) =>
                {
                    ran = true;
                    return Task.CompletedTask;
                }))
            {
                if (!await shell.RunAsync("probe.run") || !ran)
                    throw new Exception("Temporary command failed");
            }
            if (shell.HasCommand("probe.run"))
                throw new Exception("Temporary command survived disposal");
            var stream = shell.AnalyzeRegionAsync<int>(
                "Probe",
                (items, _) => [new(0.5, items.Count), new(1, items.Count)],
                n => count += n,
                keys: [key]
            );
            shell.Doc.Merge([shell.Doc.Node(shell.Camera.Center + new Avalonia.Point(100, 100))]);
            if (!await stream || count != 3)
                throw new Exception("Unrelated change cancelled analysis");
            var stale = shell.AnalyzeRegionAsync<int>(
                "Probe",
                (items, _) => [new(1, items.Count)],
                _ => throw new Exception("Published stale region"),
                keys: [key]
            );
            shell.Doc.Commit([
                shell.Doc.Find(key)! with
                {
                    Tags = new Dictionary<string, string>() { ["name"] = "changed" },
                },
            ]);
            if (await stale)
                throw new Exception("Related change accepted");
            shell.UpdateLayout();
            if (!HasLabel("Validation (0)"))
                throw new Exception("Custom validation did not follow edits");
            shell.Run("validation.toggle");
            Program.Log("Custom rule without bundled validation passed.");
            var region = shell.AnalyzeRegionAsync<int>(
                "Region",
                (items, _) => [new(1, items.Count)],
                n => count = n,
                bounds: new Avalonia.Rect(shell.Camera.Center, new Avalonia.Size(50, 50)).Inflate(1)
            );
            if (!await region || count != 1)
                throw new Exception("Region snapshot included outside features");
            var cancelled = shell.AnalyzeRegionAsync<int>(
                "Cancelled",
                (items, _) => [new(1, items.Count)],
                _ => throw new Exception("Published cancelled analysis")
            );
            var lifetime = shell.DocumentLifetime;
            shell.Select(key);
            shell.ActivateTool("probe");
            if (shell.Selected != key)
                throw new Exception("Tool lost selection");
            shell.Replace(new Document(), "Empty", false);
            try
            {
                await cancelled;
                throw new Exception("Replacement did not cancel analysis");
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            if (shell.ActiveTool != null || probe.Calls.Last() != "exit")
                throw new Exception("Plugin state survived replacement");
            Program.Log("Plugin tools, background analysis and document cancellation passed.");
            shell.sections.SelectedIndex = 0;
            static Button Action(Window window, string label) =>
                window
                    .GetVisualDescendants()
                    .OfType<Button>()
                    .Single(b =>
                        b.Content is StackPanel row
                        && row.Children.OfType<TextBlock>().Any(t => t.Text == label)
                    );
            async Task CheckDependencies()
            {
                var window = shell.SettingsDialog();
                window.ShowInTaskbar = window.ShowActivated = false;
                var closed = window.ShowDialog(shell);
                window.UpdateLayout();
                CheckBox Toggle(string name) =>
                    window
                        .GetVisualDescendants()
                        .OfType<CheckBox>()
                        .Single(box => box.Content as string == name);
                Toggle(consumer.Name).IsChecked = true;
                window.UpdateLayout();
                var enable = Action(window, "Enable all");
                var approvals = window
                    .GetVisualDescendants()
                    .OfType<CheckBox>()
                    .Where(box =>
                        box.Content is string text && text.StartsWith("I trust ", StringComparison.Ordinal)
                    )
                    .ToArray();
                if (approvals.Length != 2 || enable.IsEnabled || dependency.Enabled || consumer.Enabled)
                    throw new Exception("Missing dependency review");
                approvals[0].IsChecked = true;
                if (enable.IsEnabled)
                    throw new Exception("Single approval authorized two DLLs");
                approvals[1].IsChecked = true;
                if (!enable.IsEnabled)
                    throw new Exception("Approvals did not enable the group");
                enable.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                if (!consumer.Enabled || !dependency.Enabled || dependency.Active || consumer.Active)
                    throw new Exception("Incorrect dependency activation");
                Toggle(dependency.Name).IsChecked = false;
                window.UpdateLayout();
                Action(window, "Disable all")
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                if (consumer.Enabled || dependency.Enabled)
                    throw new Exception("Failed to disable dependents");
                Action(window, "Done")
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await closed;
                if (shell.OwnedWindows.Any())
                    throw new Exception("Unnecessary restart after reverting dependencies");
                PluginHost.Log("Dependency approvals and dependent disable review passed.");
            }
            await CheckDependencies();
            // Pick independent plugins explicitly. Import order may put a dependent first.
            var toggled = new[] { "files", "changes" }
                .Select(id => configuration.Entries.Single(e => e.Id == id))
                .ToArray();
            async Task ClickDone(bool change, bool revert = false)
            {
                var window = shell.SettingsDialog();
                window.ShowInTaskbar = window.ShowActivated = false;
                var closed = window.ShowDialog(shell);
                window.UpdateLayout();
                if (change)
                {
                    foreach (var entry in toggled)
                    {
                        var box = window
                            .GetVisualDescendants()
                            .OfType<CheckBox>()
                            .Single(b => b.Content as string == entry.Name);
                        box.IsChecked = !box.IsChecked;
                        if (revert)
                            box.IsChecked = !box.IsChecked;
                    }
                }
                if (window.OwnedWindows.Any())
                    throw new Exception("Restart prompt appeared before Done");
                Action(window, "Done")
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await closed;
            }
            await ClickDone(true, true);
            if (shell.OwnedWindows.Any())
                throw new Exception("Unexpected restart for reverted changes");
            await ClickDone(true);
            var prompt = shell.OwnedWindows.Single(w => w.Title == "Restart AtlasForge?");
            prompt.UpdateLayout();
            prompt
                .GetVisualDescendants()
                .OfType<Button>()
                .First(b => b.IsCancel)
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            if (
                shell.Commands.Any(id => id is not ("validation.scan" or "validation.toggle"))
                || toggled.Any(e => !e.Enabled)
            )
                throw new Exception("Deferring restart lost settings or changed the active plugins");
            await ClickDone(false);
            if (shell.OwnedWindows.Any())
                throw new Exception("Unexpected repeat restart prompt");
            Program.Log("Plugin restart on Done, multiple changes, Later and revert passed.");
            Program.Log("Base window and plugin settings passed with all plugins disabled.");
        }
        finally
        {
            shell.Close();
            scratch.Delete(true);
            if (probe.Initialized)
                throw new Exception("Plugin shutdown did not complete.");
        }
        if (!Downloads.Live)
        {
            var source = Required<LivePlugin>();
            Downloads.PauseWithError(new HttpRequestException("HTTP 429 Too Many Requests"));
            if (source.Online)
                throw new Exception("An OSM error should pause only OSM downloads.");
            UpdateLayout();
            var details = this.GetVisualDescendants()
                .OfType<TextBlock>()
                .Single(t => t.Text == "View details");
            if (!details.IsEffectivelyVisible)
                throw new Exception("Live error toast is hidden.");
            details
                .FindAncestorOfType<Button>()!
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            var alert = OwnedWindows.Single(w => w.Title == "Live data paused");
            alert.UpdateLayout();
            if (
                !alert
                    .GetVisualDescendants()
                    .OfType<TextBlock>()
                    .Any(t => t.Text?.Contains("HTTP 429") == true)
            )
                throw new Exception("Live error details are missing.");
            alert.Close();
            Downloads.Live = false;
            if (details.IsEffectivelyVisible)
                throw new Exception("Live error toast stayed visible after clearing the error.");
            Program.Log("Live error toast and details passed.");
        }
        ExerciseImageryCache();
        await ExerciseViewMenu();
        await ExerciseKeybinds();
        var searchKey = new KeyEventArgs
        {
            Key = Avalonia.Input.Key.F,
            KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift,
        };
        if (!DispatchShortcut(ShortcutScope.Map, searchKey))
            throw new Exception("Search shortcut did not run.");
        var search = OwnedWindows.Single(w => w.Title == "Search OpenStreetMap");
        search.UpdateLayout();
        var query = search.GetVisualDescendants().OfType<TextBox>().Single();
        query.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Avalonia.Input.Key.Escape });
        if (search.IsVisible)
            throw new Exception("Escape did not close search.");
        Program.Log("Search shortcut and dismissal passed.");
        await ExerciseSearch();
        foreach (var keys in new[] { false, true })
        {
            var dialog = SettingsDialog(keys ? "keys" : null);
            dialog.WindowStartupLocation = WindowStartupLocation.Manual;
            dialog.Position = new(-6900, -6900);
            dialog.ShowInTaskbar = dialog.ShowActivated = false;
            var closed = dialog.ShowDialog(this);
            if (sections.SelectedIndex != (keys ? pageIndices["keys"] : 0))
                throw new Exception("Wrong settings section");
            for (int i = 0; i < sections.Items.Count; i++)
            {
                sections.SelectedIndex = i;
                dialog.UpdateLayout();
            }
            if (!keys)
            {
                sections.SelectedIndex = 0;
                dialog.UpdateLayout();
                var toggle = dialog
                    .GetVisualDescendants()
                    .OfType<CheckBox>()
                    .Single(c => c.Content as string == "Snap to nodes and ways");
                toggle.IsChecked = false;
                if (Preferences.Get("Snap", true) || ReadPreferences() != (true, true, false))
                    throw new Exception("Snapping preference was not saved independently");
                toggle.IsChecked = true;
            }
            dialog.Close();
            await closed;
        }
        Program.Log("Settings navigation, reopening and preference saving passed.");
    }

    /// <summary>Checks the preset picker, brand search and undo after applying tags.</summary>
    async void ExercisePresets()
    {
        Preferences.Path = Path.GetTempFileName();
        try
        {
            await ExerciseSettings();
        }
        finally
        {
            File.Delete(Preferences.Path!);
            Preferences.Path = null;
        }
        Required<PresetsPlugin>().UseCatalog(await Required<PresetsPlugin>().initialCatalog);
        var node = Doc.Node(Camera.Center);
        Commit([node], node.Key);
        Run("Preset");
        await Task.Delay(240);
        var picker = Required<PresetsPlugin>().Picker ?? throw new Exception("Missing preset dropdown");
        await picker.ExerciseSearch();
        var tags = Doc.Find(node.Key)!.Tags;
        if (
            tags["amenity"] != "fast_food"
            || tags["name"] != "McDonald's"
            || tags["cuisine"] != "burger"
            || tags["brand:wikidata"] != "Q38076"
            || tags["opening_hours"] != "Mo-Su 06:00-23:00"
        )
            throw new Exception("Form edit failed");
        Run("Undo");
        if (Doc.Find(node.Key)!.Tags.Count != 0)
            throw new Exception("Preset undo");
        Run("Redo");
        if (Doc.Find(node.Key)!.Get("name") != "McDonald's")
            throw new Exception("Preset redo");
        var next = Doc.Node(Camera.Center);
        Commit([next], next.Key);
        await Task.Delay(100);
        Run("Preset");
        await Task.Delay(200);
        var reopened = Required<PresetsPlugin>().Picker ?? throw new Exception("Dropdown did not reopen");
        reopened.ExerciseRecent();
        if (Doc.Find(next.Key)!.Get("name") != "McDonald's")
            throw new Exception("Quick preset selection failed");
        Program.Log("Preset picker, brand search, changes and undo/redo passed.");
        closing = true;
        Close();
    }

    /// <summary>Checks view restoration, world mode and recovery from an invalid saved view.</summary>
    async void ExerciseStartup(object? sender, EventArgs args)
    {
        static void Check(bool ok, string message)
        {
            if (!ok)
                throw new Exception(message);
        }
        var dir = Directory.CreateTempSubdirectory("AtlasForge-view-");
        var path = Required<NavigationPlugin>().viewPath = Path.Combine(dir.FullName, "view.json");
        try
        {
            Check(Camera.Overview && Camera.Zoom == Camera.WorldZoom, "First launch must show the world");
            var target = Mercator.Project(-33.8688, 151.2093);
            Camera.Center = target;
            Camera.Zoom = 12.75;
            View();
            await Task.Delay(1550);
            Check(File.Exists(path), "Settled view was not saved");
            Run("World");
            Required<NavigationPlugin>().StartMap(false);
            Check(
                Camera.Overview && Camera.Zoom == 12.75 && (Camera.Center - target).ToVector().Length < 1e-6,
                "Restore tiled view"
            );
            Camera.Center = target + new Point(421, 79);
            Camera.Zoom = 18.35;
            View();
            var end = Camera.Center;
            Run("World");
            Required<NavigationPlugin>().SaveView();
            Required<NavigationPlugin>().StartMap(true);
            Check(Camera.Overview && Camera.Zoom == Camera.WorldZoom, "Forced world startup");
            Required<NavigationPlugin>().StartMap(false);
            Check(
                !Camera.Overview && Camera.Zoom == 18.35 && (Camera.Center - end).ToVector().Length < 1e-6,
                "Forced world startup preserves the saved view"
            );
            IsLocal = true;
            Camera.Center = target;
            Camera.Zoom = 17;
            View();
            Required<NavigationPlugin>().SaveView();
            IsLocal = false;
            Required<NavigationPlugin>().StartMap(false);
            Check(
                !Camera.Overview && Camera.Zoom == 18.35 && (Camera.Center - end).ToVector().Length < 1e-6,
                "Restore edit after local file"
            );
            foreach (var bad in new[] { "broken", "{}", """{"Latitude":99,"Longitude":0,"Zoom":16}""" })
            {
                File.WriteAllText(path, bad);
                Required<NavigationPlugin>().StartMap(false);
                Check(Camera.Overview && Camera.Zoom == Camera.WorldZoom, "Invalid view fallback");
            }
            Program.Log(
                "First launch, tile and edit restore, world override, local file and invalid view checks passed."
            );
        }
        finally
        {
            Required<NavigationPlugin>().viewPath = null;
            File.Delete(path);
            dir.Delete();
        }
        closing = true;
        Close();
    }

    /// <summary>Creates a grid of buildings around the map center for repeatable offline tests.</summary>
    internal static IEnumerable<Feature> Synthetic(int radius)
    {
        long id = 1;
        var building = new Dictionary<string, string> { { "building", "yes" } };
        var revision = new OsmRevision("Example", DateTimeOffset.UnixEpoch, 1);
        for (int i = -radius; i < radius; i++)
        for (int j = -radius; j < radius; j++)
        {
            var p = new Point(Mercator.World / 2 + i * 1.1, Mercator.World / 2 + j * 0.72);
            var first = id;
            foreach (var d in new Point[] { default, new(0.85, 0), new(0.85, 0.54), new(0, 0.54) })
                yield return new(Key.N(id++), 1, p + d, [], null);
            yield return new(
                new(Kind.Way, first),
                1,
                default,
                [first, first + 1, first + 2, first + 3, first],
                building
            )
            {
                Revision = revision,
            };
        }
    }

    // Sample the diff alone, with and without the inserted vertex's hover handle.
    unsafe void CheckDiffHandles()
    {
        var layer = new ChangeOverlay(this) { ShowAll = true };
        layer.Measure(Camera.Size);
        layer.Arrange(new Rect(Camera.Size));
        layer.Rebuild(new ChangeGeometry(Doc));
        using var image = new RenderTargetBitmap(new(420, 380));
        var way = Doc.Items.Values.Single(f => f.Nodes.Length == 3);
        var selection = Selection;
        var previous = Hover;
        Select(null);
        Hover = null;
        image.Render(layer);
        uint Pixel(int x, int y = 350)
        {
            uint pixel = 0;
            image.CopyPixels(new PixelRect(x, y, 1, 1), (IntPtr)(&pixel), 4, 4);
            return pixel;
        }
        if (Pixel(300) == 0 || Pixel(250) == 0)
            throw new Exception("Diff strokes must continue through hidden vertices");
        Hover = Doc.Index.Shapes[way.Key];
        image.Render(layer);
        if (Pixel(300) != 0 || Pixel(250) == 0)
            throw new Exception("Diff strokes must leave vertex handles visible");
        Hover = null;
        Select(way.Key);
        image.Render(layer);
        if (Pixel(250) != 0)
            throw new Exception("Diff covered the normal way selection");
        image.Render(Surface);
        if (Pixel(300, 353) == 0 || Pixel(250, 353) != 0)
            throw new Exception("Selected way must show its inserted handle without hover");
        Select(null);
        image.Render(Surface);
        if (Pixel(300, 353) != 0)
            throw new Exception("Deselection must hide the inserted handle");
        Hover = previous;
        SelectMany(selection);
        Program.Log("Diff pixel check passed for vertex, edge and selected way.");
    }

    async Task ExerciseHistory()
    {
        var history = Required<LivePlugin>().History;
        var lookup = history.Lookup;
        var area = Doc.Items.Values.First(f => f.Closed);
        Feature Version(int number) =>
            number == 1
                ? area
                : area with
                {
                    Version = number,
                    Revision = new("Sample mapper", DateTimeOffset.UnixEpoch, 32),
                    Tags = new Dictionary<string, string>
                    {
                        ["building"] = number % 2 == 0 ? "house" : "yes",
                        [number % 2 == 0 ? "name" : "historic"] = number % 2 == 0 ? "Oak House" : "yes",
                        ["description"] = number > 75 ? "Corner building" : new string('x', number % 5 * 65),
                    },
                };
        var versions = Enumerable.Range(1, 80).Select(Version).Reverse().ToArray();
        var entries = versions
            .Select((v, i) => new FeatureHistory.Entry(v, versions.ElementAtOrDefault(i + 1)))
            .ToArray();
        history.Lookup = (key, _) => Task.FromResult<FeatureHistory.Entry[]>(key == area.Key ? entries : []);
        try
        {
            Select(area.Key);
            UpdateLayout();
            var label = this.GetVisualDescendants()
                .OfType<TextBlock>()
                .Single(t =>
                    t.Text == $"Last edited by: Example - {DateTimeOffset.UnixEpoch.LocalDateTime:d MMM yyyy}"
                    && t.IsEffectivelyVisible
                );
            var footer = label.FindAncestorOfType<DockPanel>()!;
            var link = footer.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Open in OSM");
            var historyButton = label.FindAncestorOfType<Button>()!;
            var linkButton = link.FindAncestorOfType<Button>()!;
            void CheckFooter()
            {
                if (
                    !link.IsEffectivelyVisible
                    || historyButton.Bounds.X != 0
                    || historyButton.Bounds.Right > linkButton.Bounds.Left
                    || Math.Abs(linkButton.Bounds.Right - footer.Bounds.Width) > 1
                )
                    throw new Exception("Inspector actions must fit on opposite sides of the footer.");
            }
            CheckFooter();
            footer.Width = 285;
            UpdateLayout();
            CheckFooter();
            footer.Width = double.NaN;
            UpdateLayout();
            historyButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            var dialog = OwnedWindows.Single(w => w.Title == $"OpenStreetMap history — {area.Key}");
            dialog.UpdateLayout();
            var list = dialog.GetVisualDescendants().OfType<ItemsControl>().Single();
            var first = list.ContainerFromIndex(0)!.GetVisualDescendants().OfType<TextBlock>().ToArray();
            if (
                !first.Any(t => t.Text == DateTimeOffset.UnixEpoch.LocalDateTime.ToString("d MMM yyyy"))
                || first.Where(t => t.Text is "+" or "−" or "~").Select(t => t.Foreground).Distinct().Count()
                    != 3
            )
                throw new Exception("Expected a date and three distinct history change colors.");
            foreach (var index in new[] { 12, 42, 79, 20, 0, 79 })
            {
                dialog.Width = index % 2 == 0 ? 410 : 750;
                dialog.Height = index % 2 == 0 ? 320 : 650;
                list.ScrollIntoView(index);
                await Task.Delay(60);
                dialog.UpdateLayout();
            }
            var labels = dialog.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
            if (
                !labels.Contains("Sample mapper")
                || !labels.Contains("yes → house")
                || !labels.Any(t => t?.StartsWith("Created") == true)
            )
                throw new Exception("Missing area history details.");
            dialog.Close();
            Program.Log("History scrolling, resizing and area version comparison passed.");
        }
        finally
        {
            history.Lookup = lookup;
            Select(null);
        }
    }

    async Task ExerciseLocalSearch()
    {
        var expected = Doc.Items.Values.Where(f => f.Get("building") == "yes").Select(f => f.Key).ToHashSet();
        LocalSearchDialog OpenSearch()
        {
            var key = new KeyEventArgs { Key = Avalonia.Input.Key.F, KeyModifiers = KeyModifiers.Control };
            if (!DispatchShortcut(ShortcutScope.Map, key))
                throw new Exception("Ctrl+F did not open local search.");
            var search = OwnedWindows.OfType<LocalSearchDialog>().Single();
            search.UpdateLayout();
            return search;
        }
        static async Task Submit(LocalSearchDialog dialog, string query)
        {
            ((StackPanel)dialog.Content!).Children.OfType<TextBox>().Single().Text = query;
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            dialog.Closed += (_, _) => done.TrySetResult();
            var select = dialog
                .GetVisualDescendants()
                .OfType<Button>()
                .Single(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Select"));
            select.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        static CheckBox Keep(LocalSearchDialog dialog) =>
            dialog
                .GetVisualDescendants()
                .OfType<CheckBox>()
                .Single(box => box.Content as string == "Keep searching");
        var dialog = OpenSearch();
        if (Keep(dialog).IsChecked != false)
            throw new Exception("Keep searching must start off.");
        await Submit(dialog, "building=yes");
        if (expected.Count == 0 || !expected.SetEquals(Selection))
            throw new Exception("Local tag search returned the wrong buildings.");
        Program.Log($"Ctrl+F selected all {Selection.Count} matching buildings.");
        CheckSelectionOverlay();
        Select(null);
        var draft = OpenSearch();
        var input = ((StackPanel)draft.Content!).Children.OfType<TextBox>().Single();
        if (input.Text != "building=yes")
            throw new Exception("Local search did not restore the last query.");
        input.Text = "name~";
        draft.GetVisualDescendants().OfType<ComboBox>().Single().SelectedIndex = (int)SelectionMode.Keep;
        draft.Close();
        var reopened = OpenSearch();
        input = ((StackPanel)reopened.Content!).Children.OfType<TextBox>().Single();
        var mode = reopened.GetVisualDescendants().OfType<ComboBox>().Single();
        if (input.Text != "name~" || mode.SelectedIndex != (int)SelectionMode.Keep)
            throw new Exception("Local search lost the draft or selection mode.");
        var arrow = (Button)input.InnerRightContent!;
        arrow.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var menu = (MenuFlyout)Avalonia.Controls.Primitives.FlyoutBase.GetAttachedFlyout(input)!;
        if (!menu.IsOpen || arrow.Bounds.Width == 0)
            throw new Exception("Search history dropdown did not open.");
        var item = (MenuItem)menu.Items[0]!;
        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        if (input.Text != "building=yes" || mode.SelectedIndex != 0 || Selection.Count != 0)
            throw new Exception("Search history did not restore the query and mode without selecting.");
        menu.Hide();
        reopened.Close();
        Program.Log("Local search draft, selection mode and history dropdown passed.");
        async Task WatchBenches()
        {
            var live = OpenSearch();
            if (Keep(live).IsChecked != false)
                throw new Exception("A stopped search was still active.");
            Keep(live).IsChecked = true;
            await Submit(live, "type:node amenity=bench");
        }
        await WatchBenches();
        var bench = new Feature(Key.N(9000001), 1, new Point(100, 100), [], new() { ["amenity"] = "bench" });
        await MergeAsync([bench, new Feature(Key.N(9000002), 1, new Point(101, 101), [])], default);
        for (int i = 0; i < 80 && Selected == null; i++)
            await Task.Delay(50);
        if (Selection.Count != 1 || Selected != bench.Key)
            throw new Exception("Keep searching missed the newly loaded bench.");
        var count = this.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "1 selected");
        var named = bench with
        {
            Key = Key.N(9000005),
            Tags = new Dictionary<string, string> { ["amenity"] = "bench", ["name"] = "Park bench" },
        };
        await MergeAsync([named], default);
        for (int i = 0; i < 80 && Selection.Count == 1; i++)
            await Task.Delay(50);
        if (count.Text != "2 selected" || Selection.Count != 2)
            throw new Exception("Selection count failed to follow new matches.");
        UpdateLayout();
        var multiple = this.GetVisualDescendants().OfType<MultiTagForm>().Single();
        if (Required<TagsPlugin>().tagForm != null)
            throw new Exception("Single-feature editor appeared for a group.");
        var fields = multiple.GetVisualDescendants().OfType<TextBox>().ToArray();
        var mixed = fields.Single(f => ToolTip.GetTip(f) as string == "name");
        if (!string.IsNullOrEmpty(mixed.Text) || mixed.Watermark != "Multiple values")
            throw new Exception("Partially tagged selection needs a mixed value.");
        var choose = (Button)mixed.InnerRightContent!;
        choose.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var values = (MenuFlyout)Avalonia.Controls.Primitives.FlyoutBase.GetAttachedFlyout(mixed)!;
        await Task.Delay(100);
        var value = (MenuItem)values.Items[0]!;
        var rendered = value
            .GetVisualDescendants()
            .OfType<TextBlock>()
            .FirstOrDefault(t => t.Text == "Park bench");
        if (
            rendered == null
            || !rendered.IsAttachedToVisualTree()
            || !rendered.IsEffectivelyVisible
            || rendered.Bounds.Width <= 0
        )
            throw new Exception("The multi-selection value was missing from the open dropdown.");
        value.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        values.Hide();
        if (mixed.Text != "Park bench" || !HasPendingEdits)
            throw new Exception("Picking an existing value must stage it for the group.");
        mixed.Clear();
        if (HasPendingEdits)
            throw new Exception("Clearing the mixed field must restore the individual values.");
        var added = fields.Single(f => f.AcceptsReturn);
        added.Text = "material=wood";
        UpdateLayout();
        using (var image = new RenderTargetBitmap(new((int)ClientSize.Width, (int)ClientSize.Height)))
        {
            image.Render((Control)Content!);
            image.Save("multi-selection.png");
        }
        if (!HasPendingEdits || ApplyPendingEdits())
            throw new Exception("Group edits need an explicit decision.");
        var apply = multiple
            .GetVisualDescendants()
            .OfType<Button>()
            .Single(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Apply to 2"));
        apply.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (
            HasPendingEdits
            || Selection.Count != 2
            || Selection.Any(k => Doc.Items[k].Get("material") != "wood")
            || Doc.Items[bench.Key].Get("name") != ""
            || Doc.Items[named.Key].Get("name") != "Park bench"
        )
            throw new Exception("Group edit changed individual tags or missed a member.");
        Doc.History(false);
        RefreshDocument();
        RefreshInspector();
        if (Selection.Any(k => Doc.Items[k].Tags.ContainsKey("material")))
            throw new Exception("Group tags were not undone together.");
        Program.Log("Live selection count, mixed tags, group edit and undo passed.");
        var selectedBeforeZoom = Selection;
        var detailZoom = Camera.Zoom;
        // The synthetic map normally stays in local-file mode at every zoom.
        var wasLocal = IsLocal;
        Camera.Zoom = 9;
        View(false);
        if (!IsLocal || Camera.Overview || !sidebar.IsVisible)
            throw new Exception("A local document switched to overview at low zoom.");
        IsLocal = false;
        Camera.Zoom = Camera.EditingZoom - 0.1;
        View(false);
        if (!Camera.Overview || sidebar.IsVisible)
            throw new Exception("Expected overview tiles with the inspector hidden.");
        if (Selection != selectedBeforeZoom || count.Text != "2 selected")
            throw new Exception("Entering the overview lost the selection.");
        Camera.Zoom = detailZoom;
        View(false);
        IsLocal = wasLocal;
        if (Camera.Overview || Selection != selectedBeforeZoom || !sidebar.IsVisible)
            throw new Exception("Returning to detail lost the selection or inspector.");
        Program.Log("Multi-selection, count and inspector survived overview zoom.");
        var stop = this.GetVisualDescendants()
            .OfType<Button>()
            .Single(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Stop searching"));
        if (!stop.IsVisible)
            throw new Exception("An automatic match stopped the search.");
        stop.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (stop.IsVisible || Selected != bench.Key)
            throw new Exception("Stopping local search should preserve the selection.");
        await WatchBenches();
        await MergeAsync([bench with { Key = Key.N(9000003) }], default);
        Select(null);
        if (stop.IsVisible || count.Text != "0 selected")
            throw new Exception("Clearing the selection left Keep searching active.");
        await WatchBenches();
        Select(Key.N(9000002));
        await MergeAsync([bench with { Key = Key.N(9000004) }], default);
        await Task.Delay(2 * UiMetrics.StatusIntervalMs);
        if (stop.IsVisible || Selection.Count != 1 || Selected != Key.N(9000002))
            throw new Exception("A later download changed the manual selection.");
        Select(null);
        Program.Log("Keep searching continued on automatic matches and stopped on manual selection changes.");
    }

    void CheckSelectionOverlay()
    {
        var original = Camera.Center;
        var center = new Point(Mercator.World / 2, Mercator.World / 2);
        var zoom = Camera.Zoom;
        using var bitmap = new RenderTargetBitmap(new((int)Camera.Size.Width, (int)Camera.Size.Height));
        foreach (var level in new[] { 17.6, 21.0 })
        {
            Camera.Zoom = level;
            Camera.Center = center;
            var timer = Stopwatch.StartNew();
            bitmap.Render(Surface);
            var initial = timer.Elapsed.TotalMilliseconds;
            timer.Restart();
            for (var i = 1; i <= 5; i++)
            {
                Camera.Center = center + new Point(i / Camera.Scale, 0);
                bitmap.Render(Surface);
            }
            var average = timer.Elapsed.TotalMilliseconds / 5;
            Program.Log(
                $"Selection overlay at z{level}: {initial:F2} ms first draw, {average:F2} ms/frame panning"
            );
            // The synthetic grid has a building corner at the world center.
            var point = Camera.Screen(center);
            unsafe
            {
                uint pixel = 0;
                bitmap.CopyPixels(new PixelRect((int)point.X, (int)point.Y, 1, 1), (IntPtr)(&pixel), 4, 4);
                if (pixel == 0)
                    throw new Exception("Missing selection highlight after panning.");
            }
        }
        Camera.Center = original;
        Camera.Zoom = zoom;
    }

    /// <summary>Simulates pointer and keyboard actions to check drawing, tag editing and navigation.</summary>
    async Task Exercise()
    {
        await ExerciseHistory();
        const string iconPrefix = "AtlasForge.Icons.";
        foreach (string resource in typeof(IconAssets).Assembly.GetManifestResourceNames())
        {
            if (
                resource.StartsWith(iconPrefix, StringComparison.Ordinal)
                && resource.EndsWith(".svg", StringComparison.Ordinal)
            )
                IconAssets.Geometry(resource[iconPrefix.Length..^4]);
        }
        var pointer = new Pointer(55, PointerType.Mouse, true);
        Point Root(Point p) => Surface.TranslatePoint(p, this)!.Value;
        void Click(
            Point p,
            int clicks = 1,
            Point? drag = null,
            KeyModifiers mods = KeyModifiers.None,
            bool right = false
        )
        {
            var pressed = new PointerPointProperties(
                right ? RawInputModifiers.RightMouseButton : RawInputModifiers.LeftMouseButton,
                right ? PointerUpdateKind.RightButtonPressed : PointerUpdateKind.LeftButtonPressed
            );
            var released = new PointerPointProperties(
                RawInputModifiers.None,
                right ? PointerUpdateKind.RightButtonReleased : PointerUpdateKind.LeftButtonReleased
            );
            Press(
                Surface,
                new PointerPressedEventArgs(Surface, pointer, this, Root(p), 1, pressed, mods, clicks)
            );
            if (drag != null)
                Move(
                    Surface,
                    new PointerEventArgs(
                        PointerMovedEvent,
                        Surface,
                        pointer,
                        this,
                        Root(drag.Value),
                        2,
                        pressed,
                        mods
                    )
                );
            Release(
                Surface,
                new PointerReleasedEventArgs(
                    Surface,
                    pointer,
                    this,
                    Root(drag ?? p),
                    3,
                    released,
                    mods,
                    right ? MouseButton.Right : MouseButton.Left
                )
            );
        }
        void Test(bool value, string reason)
        {
            if (!value)
                throw new InvalidOperationException(reason);
        }
        Replace(new Document(), "UI checks", false);
        void PressMapKey(Avalonia.Input.Key key) =>
            Keys(Surface, new KeyEventArgs { Key = key, Source = Surface });
        Button WithTip(string tip) =>
            this.GetVisualDescendants().OfType<Button>().Single(b => ToolTip.GetTip(b) as string == tip);
        Test(ActiveMode == null, "Start in Standard");
        PressMapKey(Avalonia.Input.Key.D2);
        Click(new(200, 200));
        Click(new(300, 200));
        var draftTool = Required<EditingPlugin>();
        Test(draftTool.Draft.Count == 2, "Start a two-point draft");
        Run("Redo");
        Test(draftTool.Draft.Count == 2, "Redo must not remove a draft vertex");
        Run("Undo");
        Test(draftTool.Draft.Count == 1, "Undo removes one draft vertex");
        CancelTool();
        Doc.Merge([
            new Feature(Key.N(2), 1, Camera.Center, []),
            new Feature(new(Kind.Way, 1), 1, default, [1, 2, 3]),
            new Feature(new(Kind.Way, 2), 1, default, []),
        ]);
        foreach (var id in new[] { 1, 2 })
        {
            var wayKey = new Key(Kind.Way, id);
            Select(wayKey);
            foreach (var command in new[] { "Child", "FirstVertex", "LastVertex" })
            {
                Test(HasCommand(command), $"Missing {command}");
                Run(command);
                Test(Selected == wayKey, $"{command} selected an unloaded endpoint");
            }
        }
        Replace(new Document(), "UI checks", false);
        var changesButton = WithTip("Review unsaved map changes");
        changesButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var changesPanel = SidePanel;
        Run("validation.toggle");
        UpdateLayout();
        Test(
            changesPanel != null && SidePanel == changesPanel && Map.Bounds.Width < Bounds.Width,
            "Validation leaves Changes open"
        );
        Run("validation.toggle");
        UpdateLayout();
        changesButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Test(SidePanel == null, "Closing Changes restores the inspector");
        var selector = WithTip("Choose mode");
        var modesMenu = (Flyout)selector.Flyout!;
        modesMenu.ShowAt(selector);
        await Task.Delay(100);
        void CaptureMenu(Flyout flyout, string file)
        {
            var content = (Control)flyout.Content!;
            var presenter = content.GetVisualAncestors().OfType<FlyoutPresenter>().First();
            using var bitmap = new RenderTargetBitmap(
                new((int)presenter.Bounds.Width, (int)presenter.Bounds.Height)
            );
            bitmap.Render(presenter);
            bitmap.Save(file);
        }
        CaptureMenu(modesMenu, "modes.png");
        var like = ((Control)modesMenu.Content!)
            .GetVisualDescendants()
            .OfType<Button>()
            .Single(b => ToolTip.GetTip(b) as string == "Add favorite");
        like.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        UpdateLayout();
        WithTip("Buildings").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Test(ActiveTool == "buildings.rectangle", "Enter Buildings from favorite");
        UpdateLayout();
        var picker = WithTip("Building type and tags");
        var buildingBar = picker.GetVisualAncestors().OfType<WrapPanel>().First();
        var squareToggle = buildingBar
            .GetVisualDescendants()
            .OfType<CheckBox>()
            .Single(c => c.Content as string == "Auto square");
        var mergeToggle = buildingBar
            .GetVisualDescendants()
            .OfType<CheckBox>()
            .Single(c => c.Content as string == "Auto merge");
        mergeToggle.IsChecked = false;
        Test(!Preferences.Get("buildings.merge", true), "Toolbar merge toggle");
        mergeToggle.IsChecked = true;
        void CaptureToolbar(string name)
        {
            UpdateLayout();
            var card = buildingBar.GetVisualAncestors().OfType<Border>().First();
            using var image = new RenderTargetBitmap(
                new((int)Math.Ceiling(card.Bounds.Width), (int)Math.Ceiling(card.Bounds.Height))
            );
            image.Render(card);
            image.Save(name);
        }
        CaptureToolbar("building-bar.png");
        var fullWidth = buildingBar.MaxWidth;
        buildingBar.MaxWidth = 580;
        CaptureToolbar("building-bar-compact.png");
        Test(
            buildingBar.Bounds.Height is > 50 and < 90 && buildingBar.Bounds.Width <= 580,
            "Building controls wrap on narrow maps"
        );
        buildingBar.MaxWidth = fullWidth;
        UpdateLayout();
        var menu = (Flyout)picker.Flyout!;
        menu.ShowAt(picker);
        await Task.Delay(100);
        CaptureMenu(menu, "buildings.png");
        async Task MenuClick(string label)
        {
            var button = ((Control)menu.Content!)
                .GetVisualDescendants()
                .OfType<Button>()
                .Single(b =>
                    ToolTip.GetTip(b) as string == label
                    || b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == label)
                );
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(100);
        }
        await MenuClick("All types");
        CaptureMenu(menu, "building-types.png");
        await MenuClick("Back to building types");
        await MenuClick("Edit tags");
        CaptureMenu(menu, "building-tags.png");
        var fields = ((Control)menu.Content!).GetVisualDescendants().OfType<TextBox>().ToArray();
        fields[0].Text = "building=garage\nroof:shape=flat";
        fields[1].Text = "Flat garage";
        await Task.Delay(80);
        await MenuClick("Save preset and apply");
        Test(
            Preferences
                .Get("buildings.configurations", new Dictionary<string, string>())
                .ContainsKey("Flat garage"),
            "Save custom building preset"
        );
        menu.ShowAt(picker);
        await Task.Delay(100);
        CaptureMenu(menu, "building-saved.png");
        var house = ((Control)menu.Content!)
            .GetVisualDescendants()
            .OfType<Button>()
            .Single(b => ToolTip.GetTip(b) as string == "building=house");
        house.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Test(Preferences.Get("buildings.tags", "") == "building=house", "Remember selected building type");
        Run("buildings.square");
        Test(
            squareToggle.IsChecked == false && !Preferences.Get("buildings.autoSquare", true),
            "Toggle auto-square"
        );
        Run("buildings.square");
        foreach (
            var (command, key, tool) in new[]
            {
                ("Point", Avalonia.Input.Key.D1, "editing.point"),
                ("Way", Avalonia.Input.Key.D2, "editing.way"),
            }
        )
        {
            UpdateLayout();
            WithTip(GetShortcut(command)!.Tip)
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Test(ActiveTool == tool, $"Buildings toolbar activates {command}");
            PressMapKey(Avalonia.Input.Key.D5);
            PressMapKey(key);
            Test(ActiveTool == tool, $"Buildings shortcut activates {command}");
            Click(new(200, 200));
            if (key == Avalonia.Input.Key.D2)
            {
                Click(new(300, 200));
                Run("Finish");
            }
            Test(
                ActiveMode?.Id == "buildings.trace"
                    && Selected is { } drawn
                    && Doc.Find(drawn) is { Closed: false } feature
                    && feature.Get("building") == "",
                $"Normal {command} drawing in Buildings"
            );
            Run("Undo");
            PressMapKey(Avalonia.Input.Key.D5);
        }
        Click(new(200, 200));
        Click(new(300, 200));
        Test(
            ActivateMode(null) && PendingOperation == null && Doc.Items.Count == 0,
            "Switch discards rectangle"
        );
        PressMapKey(Avalonia.Input.Key.D2);
        Click(new(200, 200));
        Click(new(300, 200));
        Test(
            PendingOperation != null && ActivateMode("buildings.trace") && PendingOperation == null,
            "Switch discards line"
        );
        PressMapKey(Avalonia.Input.Key.D4);
        Test(ActiveTool == "buildings.squared-area", "Squared Area shortcut");
        Click(new(200, 200));
        Click(new(300, 200));
        Click(new(300, 300));
        Test(
            PendingOperation != null
                && ActivateMode(null)
                && PendingOperation == null
                && Doc.UndoCount == 0
                && Doc.Items.Count == 0,
            "Switch discards area without committing it"
        );
        Test(ActivateMode("buildings.trace"), "Return to Buildings");
        Click(new(200, 200));
        PressMapKey(Avalonia.Input.Key.Escape);
        Test(PendingOperation == null && ActiveTool == "buildings.rectangle", "Cancel rectangle");
        Click(new(200, 200));
        Click(new(300, 200));
        Click(new(300, 300));
        var firstBuilding = Doc.Items.Values.Single(f => f.Closed);
        Test(firstBuilding.Get("building") == "house" && Selected == null, "Building tags and selection");
        foreach (var bypass in new[] { false, true })
        {
            var modifier = bypass ? KeyModifiers.Alt : KeyModifiers.None;
            Click(new(204, 305), mods: modifier);
            var start = PendingOperation!.PreviewPoints.Single();
            Test(
                (start == Doc.Index.Shapes[firstBuilding.Key].Points[3]) != bypass,
                "First corner snap and Alt bypass"
            );
            Click(new(296, 304), mods: modifier);
            var end = PendingOperation!.PreviewPoints.Last();
            Test(
                (end == Doc.Index.Shapes[firstBuilding.Key].Points[2]) != bypass,
                "Second corner takes priority over parallel alignment unless Alt is held"
            );
            PressMapKey(Avalonia.Input.Key.Escape);
            Click(new(200, 300));
            Click(new(211, 204), mods: modifier);
            Test(
                (PendingOperation!.PreviewPoints.Last() == Doc.Index.Shapes[firstBuilding.Key].Points[0])
                    != bypass,
                "Projected endpoint reaches corner outside pointer radius"
            );
            PressMapKey(Avalonia.Input.Key.Escape);
            Click(new(210, 305), mods: modifier);
            Click(new(290, 307), mods: modifier);
            var wall = PendingOperation!.PreviewPoints.ToArray();
            Test(
                (wall[0].Y == Doc.Index.Shapes[firstBuilding.Key].Points[3].Y) != bypass,
                "First edge snap and Alt bypass"
            );
            Test((wall[0].Y == wall[1].Y) != bypass, "Nearby wall alignment and Alt bypass");
            Click(new(290, 370));
            Test(
                Doc.Items.Values.Count(f => f.Closed) == (bypass ? 2 : 1),
                "Shared walls merge and gaps remain separate"
            );
            Run("Undo");
        }
        Click(new(250, 250));
        Click(new(350, 250));
        Click(new(350, 350));
        Test(Doc.Items.Values.Single(f => f.Closed).Nodes.Length == 9, "Merged footprint");
        Run("Undo");
        Test(Doc.Find(firstBuilding.Key) != null && Doc.Items.Count == 5, "Restore building");
        PressMapKey(Avalonia.Input.Key.Escape);
        Select(firstBuilding.Key);
        PressMapKey(Avalonia.Input.Key.D5);
        Test(ActiveTool == "buildings.rectangle", "Rectangle shortcut");
        Click(new(420, 200));
        Click(new(500, 300));
        Test(Doc.Items.Count == 10, "Two-click aligned rectangle");
        PressMapKey(Avalonia.Input.Key.D3);
        Click(new(200, 400));
        Click(new(300, 400));
        Click(new(306, 490));
        Run("Finish");
        Test(
            Selected is { } selected
                && Doc.Find(selected) is { } original
                && original.Nodes.Length == 4
                && original.Get("area") == "yes"
                && original.Get("building") == ""
                && Math.Abs(Camera.Screen(Doc.Index.Shapes[selected].Points[2]).X - 306) < 0.1,
            "Ordinary Area keeps geometry and tags in Buildings mode"
        );
        Run("Undo");
        UpdateLayout();
        WithTip(GetShortcut("buildings.squared-area")!.Tip)
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Test(ActiveTool == "buildings.squared-area", "Select Squared Area");
        Click(new(200, 400));
        Click(new(300, 400));
        Click(new(306, 490));
        Run("Finish");
        Test(
            Doc.Items.Values.Count(f => f.Closed && f.Get("building") == "house" && f.Nodes.Length == 5) == 3
                && Selected == null,
            "Squared area"
        );
        foreach (var offset in new[] { -18, 18 })
        {
            Test(ActiveTool == "buildings.squared-area" && PendingOperation == null, "Ready for next area");
            var x = offset < 0 ? 370 : 530;
            Click(new(x, 400));
            Click(new(x + 100, 400));
            Click(new(x + 100, 490));
            Click(new(x + offset, 490));
            var corner = PendingOperation!.PreviewPoints.Last();
            Test(Math.Abs(Camera.Screen(corner).X - x) < 0.01, "Snap closing corner from either side");
            var before = Doc.Items.Count;
            PressMapKey(Avalonia.Input.Key.Enter);
            Test(
                ActiveTool == "buildings.squared-area"
                    && PendingOperation == null
                    && Selected == null
                    && Doc.Items.Count == before + 5
                    && Doc.Index.Shapes.Values.Any(s =>
                        s.Data.Closed && s.Points.Length == 5 && s.Points[3] == corner
                    ),
                "Enter commits four corners and keeps Squared Area active"
            );
        }
        Test(
            ActivateMode(null)
                && !Tools.Contains("buildings.rectangle")
                && !Tools.Contains("buildings.squared-area")
                && !HasCommand("buildings.squared-area")
                && Required<EditingPlugin>().modes[3].IsEffectivelyVisible
                && !HasCommand("buildings.square")
                && ActivateMode("buildings.trace")
                && ActivateMode(null),
            "Leave and reenter Buildings"
        );
        Program.Log("Modes, building rectangles, merge undo, alignment and area defaults passed.");
        var presets = Required<PresetsPlugin>();
        presets.UseCatalog(await presets.initialCatalog);
        async Task CheckAutoOpen(string geometry)
        {
            await Task.Delay(120);
            var picker = presets.Picker ?? throw new Exception($"Missing {geometry} preset dropdown");
            Test(
                picker.IsOpen && picker.Target == presets.PickerAnchor && picker.Target != null,
                $"Anchor {geometry} presets in the inspector"
            );
            picker.Hide();
            Test(!HasPendingEdits, $"Dismiss {geometry} presets without editing");
        }

        Replace(new Document(), "UI checks", false);
        PressMapKey(Avalonia.Input.Key.D1);
        UpdateLayout();
        var canvas = Map.Bounds;
        Click(new(210, 210));
        UpdateLayout();
        Test(
            sidebar.IsVisible && Map.Bounds == canvas && Surface.Bounds == canvas,
            "Stable map on selection"
        );
        Test(Doc.Changes == 1, "Draw node");
        await CheckAutoOpen("point");
        Select(Selected);
        await Task.Delay(80);
        Test(presets.Picker == null, "Reselecting a point leaves presets closed");
        var validationTarget = Selected;
        Select(null);
        var validationButton = WithTip("Review issues or validate all loaded data");
        Test(validationButton.TranslatePoint(default, this)?.X < 40, "Validation button at bottom left");
        validationButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        UpdateLayout();
        var validationGroup = this.GetVisualDescendants().OfType<ValidationPanel.CategoryView>().Single();
        var issueButton = validationGroup.Rows.GetVisualDescendants().OfType<Button>().First();
        issueButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        UpdateLayout();
        Test(
            Selected == validationTarget
                && sidebar.IsVisible
                && SidePanel == null
                && validationGroup.IsEffectivelyVisible,
            "Validation and tag inspector visible together"
        );
        Test(
            Math.Abs(Camera.Screen(Doc.Find(validationTarget!.Value)!.Position).X - MapViewport.Center.X) < 2,
            "Validation centers in the visible map"
        );
        using (var preview = new RenderTargetBitmap(new((int)ClientSize.Width, (int)ClientSize.Height)))
        {
            preview.Render(this);
            preview.Save("validation.png");
        }
        var name = Required<TagsPlugin>().tagForm!.Inputs["name"];
        int history = Doc.UndoCount;
        name.Focus();
        name.Text = "UI";
        name.Text = "UI check";
        name.CaretIndex = 2;
        Test(Required<TagsPlugin>().tagForm!.Raw.Text == "name=UI check", "Field to raw tags");
        await Task.Delay(UiMetrics.TagEditDelayMs + 150);
        Test(
            Doc.Items.Values.Single().Get("name") == "UI check" && Doc.UndoCount == history + 1,
            "Apply one edit after a typing pause"
        );
        Test(
            Required<TagsPlugin>().tagForm!.Inputs["name"] == name && name.CaretIndex == 2,
            "Preserve active field"
        );
        Test(
            validationButton.Content is TextBlock { Text: "Validation (1)" },
            "Validation follows tag changes"
        );
        Run("validation.toggle");
        UpdateLayout();
        Test(
            Map.Bounds == canvas && Required<TagsPlugin>().tagForm!.Inputs["name"] == name,
            "Closing validation preserves the inspector"
        );
        Program.Log("Left validation dock, map centering and simultaneous tag editing passed.");
        name.Text = "After blur";
        Required<TagsPlugin>().tagForm!.Raw.Focus();
        Test(Doc.Items.Values.Single().Get("name") == "After blur", "Immediate field blur");
        Required<TagsPlugin>().tagForm!.Raw.Text = "name=UI check\nname=Duplicate";
        await Task.Delay(UiMetrics.TagEditDelayMs + 150);
        Test(
            !ApplyPendingEdits() && Doc.Items.Values.Single().Get("name") == "After blur",
            "Reject duplicate keys"
        );
        Required<TagsPlugin>().tagForm!.Raw.Text = "name=UI check\naddr:street=Main St\ncustom=a=b";
        Test(Required<TagsPlugin>().tagForm!.Inputs["addr:street"].Text == "Main St", "Pasted address");
        Required<TagsPlugin>().tagForm!.Inputs["addr:city"].Focus();
        Test(Doc.Items.Values.Single().Get("custom") == "a=b", "Apply raw tags on blur");
        Required<TagsPlugin>().tagForm!.Inputs["addr:city"].Text = "Ankeny";
        Test(ApplyPendingEdits() && Doc.Items.Values.Single().Get("custom") == "a=b", "Keep custom tags");
        Test(Doc.Items.Values.Single().Get("name") == "UI check", "Tag editing");
        Click(Camera.Screen(Doc.Items.Values.Single().Position), drag: new(290, 280));
        Test(
            (Camera.Screen(Doc.Items.Values.Single().Position) - new Point(290, 280)).ToVector().Length
                < 0.01,
            "Drag node"
        );
        PressMapKey(Avalonia.Input.Key.D3);
        Click(new(200, 400));
        Click(new(400, 400));
        Click(new(300, 500));
        Run("Finish");
        Test(Doc.Items.Values.Any(Doc.IsArea), "Draw polygon");
        Test(sidebar.IsVisible, "Inspect newly drawn area");
        await CheckAutoOpen("area");
        Required<TagsPlugin>().tagForm!.Raw.Text =
            "building=apartments\naddr:housenumber=2333\naddr:street=Southwest Plaza Parkway\naddr:city=Ankeny\naddr:state=IA\naddr:postcode=50023\nbuilding:levels=2\nroof:levels=1";
        Test(Required<TagsPlugin>().tagForm!.Inputs["building:levels"].Text == "2", "Apartment fields");
        Required<TagsPlugin>().tagForm!.Inputs["building:levels"].Text = "3";
        await Task.Delay(UiMetrics.TagEditDelayMs + 150);
        Test(Doc.Find(Selected!.Value)!.Get("building:levels") == "3", "Apartment levels");
        UpdateLayout();
        using var inspectorImage = new RenderTargetBitmap(
            new((int)sidebar.Bounds.Width, (int)sidebar.Bounds.Height)
        );
        inspectorImage.Render(sidebar);
        inspectorImage.Save("inspector.png");
        Click(new(300, 440));
        UpdateLayout();
        Test(Map.Bounds == canvas && Surface.Bounds == canvas, "Stable map on deselection");
        Test(Selected == null && !sidebar.IsVisible && !splitter.IsVisible, "Deselect inside area");
        void HoverAt(Point p) =>
            Move(
                Surface,
                new PointerEventArgs(
                    PointerMovedEvent,
                    Surface,
                    pointer,
                    this,
                    Root(p),
                    4,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other),
                    KeyModifiers.None
                )
            );
        HoverAt(new(300, 440));
        Test(Hover == null, "Clear area center ignores hover");
        HoverAt(new(300, 418));
        Test(Hover?.IsArea == true, "Hover inside area band");
        void CheckMenuOnly(Point position, bool area)
        {
            Click(position, right: true);
            UpdateLayout();
            Test(
                featureMenu?.IsOpen == true
                    && Selected is { Type: Kind.Way } hit
                    && Doc.Index.Shapes[hit].IsArea == area
                    && !sidebar.IsVisible
                    && !splitter.IsVisible,
                "Right-click highlights the menu target without opening the inspector"
            );
            featureMenu!.Close();
            Test(Selected == null && !sidebar.IsVisible, "Closing the menu leaves the inspector closed");
        }
        CheckMenuOnly(new(300, 418), true);
        Click(new(300, 418));
        Test(Selected == Hover?.Data.Key && sidebar.IsVisible, "Select inside area band");
        var apartment = Doc.Find(Selected!.Value)!;
        var marker = new Point(300, 450);
        var tags = apartment.Tags.ToDictionary();
        tags["name"] = "Park Apartments";
        Commit([apartment with { Tags = tags }], null);
        for (int attempt = 0; attempt < 100 && PickOverlay(marker) == null; attempt++)
            await Task.Delay(20);
        Test(PickOverlay(marker) == apartment.Key, "Visible apartment marker");
        var beforeMarkerClick = Doc.UndoCount;
        HoverAt(marker);
        Test(Hover?.Data.Key == apartment.Key, "Hover apartment marker");
        CheckMenuOnly(marker, true);
        Click(marker);
        Test(Selected == apartment.Key && sidebar.IsVisible, "Select apartment by marker");
        Test(Doc.UndoCount == beforeMarkerClick, "Marker selection leaves geometry unchanged");
        var display = Required<DisplayPlugin>().labelsLayer;
        display.Names = false;
        Click(marker);
        Test(Selected == null, "Hidden area marker ignores clicks");
        display.Names = true;
        Program.Log("Named area marker hover, menu and selection passed.");
        Click(new(300, 440));
        Click(new(300, 400));
        Test(Selected?.Type == Kind.Way && sidebar.IsVisible, "Inspect area edge");
        PressMapKey(Avalonia.Input.Key.D2);
        Click(new(200, 350));
        Click(new(400, 350));
        Run("Finish");
        await CheckAutoOpen("way");
        var source = Doc.Items.Values.Single(f => f.Nodes.Length == 2);
        var polygon = Doc.Items.Values.Single(Doc.IsArea);
        var endpoint = Key.N(source.Nodes[0]);
        var beforeSnap = Doc.UndoCount;
        Click(new(200, 350), drag: new(260, 396));
        Test(
            Doc.UndoCount == beforeSnap + 1
                && Doc.Items[polygon.Key].Nodes[1] == endpoint.Id
                && Math.Abs(Camera.Screen(Doc.Items[endpoint].Position).Y - 400) < 0.01,
            "Drag onto an edge inserts the same vertex"
        );
        Run("Undo");
        Test(Doc.Items[polygon.Key].Nodes.SequenceEqual(polygon.Nodes), "Undo edge connection");
        Click(new(200, 350), drag: new(205, 399));
        Test(
            Doc.Find(endpoint) == null && Doc.Items[source.Key].Nodes[0] == polygon.Nodes[0],
            "Drag near a corner shares its node"
        );
        Run("Undo");
        Test(Doc.Items[source.Key].Nodes[0] == endpoint.Id && Doc.Find(endpoint) != null, "Undo node merge");
        Program.Log("Node and edge drag snapping with undo passed.");
        Click(new(300, 350), 2);
        await Task.Delay(80);
        Test(presets.Picker == null, "Inserting a vertex leaves presets closed");
        Program.Log("Preset dropdown opened for new points, ways and areas only.");
        Test(Doc.Items.Values.Any(f => f.Nodes.Length == 3), "Insert vertex");
        Run("Undo");
        Test(Doc.Items.Values.Any(f => f.Nodes.Length == 2), "Undo insertion");
        Run("Redo");
        Test(Doc.Items.Values.Any(f => f.Nodes.Length == 3), "Redo insertion");
        CheckDiffHandles();
        Select(null);
        CheckMenuOnly(new(250, 350), false);
        Click(new(300, 350), right: true);
        Test(
            featureMenu?.IsOpen == true && Selected?.Type == Kind.Node && !sidebar.IsVisible,
            "Right-click highlights the vertex"
        );
        var splitItem = featureMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "Split"));
        Test(
            ((Grid)splitItem.Header!).Children.OfType<TextBlock>().Last().Text == "X",
            "Show current shortcut"
        );
        Test(
            !featureMenu.Items.OfType<MenuItem>().Any(item => Equals(item.Tag, "Combine")),
            "Hide invalid combine"
        );
        splitItem.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Test(Selection.Count == 2, "Split at selected vertex");
        Click(new(250, 350));
        Click(new(350, 350), mods: KeyModifiers.Shift);
        Test(Selection.Count == 2, "Shift-select both lines");
        var splitLines = Selection.ToArray();
        Commit(
            splitLines.Select(
                (key, i) =>
                    Doc.Items[key] with
                    {
                        Tags = new Dictionary<string, string> { ["name"] = i == 0 ? "East" : "West" },
                    }
            ),
            null
        );
        SelectMany(splitLines);
        var beforeCombine = Doc.State;
        Click(new(250, 350), right: true);
        var conflictItem = featureMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "Combine"));
        conflictItem.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        var conflictDialog = OwnedWindows.Single(w => w.Title == "Combine");
        conflictDialog.UpdateLayout();
        Test(
            conflictDialog
                .GetVisualDescendants()
                .OfType<TextBlock>()
                .Any(t =>
                    t.Text is { } text
                    && text.Contains("name")
                    && text.Contains("East")
                    && text.Contains("West")
                )
                && Doc.State == beforeCombine,
            "Combine lists conflicting tags without editing"
        );
        conflictDialog.Close();
        Run("Undo");
        SelectMany(splitLines);
        Program.Log("Right-click Combine conflict dialog passed.");
        PressMapKey(Avalonia.Input.Key.Apps);
        var combine = featureMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "Combine"));
        combine.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Program.Log("Feature menu, shortcut labels and combined selection passed.");
        Test(Selection.Count == 1 && Doc.Items[Selection[0]].Nodes.Length == 3, "Combine lines");
        PressMapKey(Avalonia.Input.Key.A);
        Click(new(450, 350));
        PressMapKey(Avalonia.Input.Key.Enter);
        Test(Doc.Items[Selection[0]].Nodes.Length == 4, "Continue a line");
        PressMapKey(Avalonia.Input.Key.D3);
        Click(new(450, 400));
        Click(new(550, 405));
        Click(new(550, 500));
        Click(new(450, 500));
        PressMapKey(Avalonia.Input.Key.Enter);
        var beforeSquare = Doc.State;
        PressMapKey(Avalonia.Input.Key.Q);
        Test(Doc.State != beforeSquare && Doc.Items[Selection[0]].Closed, "Square a building");
        var squaredState = Doc.State;
        var squaredSelection = Selection;
        PressMapKey(Avalonia.Input.Key.Q);
        Test(Doc.State == squaredState && Selection == squaredSelection, "Repeated square is a no-op");
        Select(Key.N(Doc.Items[Selection[0]].Nodes[0]));
        var cornerSelection = Selection;
        PressMapKey(Avalonia.Input.Key.Q);
        Test(Doc.State == squaredState && Selection == cornerSelection, "Square ignores a selected corner");
        Test(!plugins.FeatureMenu(this).Any(entry => entry.Id == "Square"), "Hide Square for a node");
        Program.Log("Drawing keys, split, Shift-selection, combine, continue and square passed.");
        CheckRelationSelection(squaredSelection[0]);
        var cameraBeforeBox = Camera.Center;
        void CheckRelationSelection(Key outer)
        {
            var corners = new Point[] { new(480, 430), new(520, 430), new(520, 470), new(480, 470) };
            var vertices = corners.Select(p => Doc.Node(Camera.World(p))).ToArray();
            var hole = Doc.Way([.. vertices.Select(n => n.Key.Id), vertices[0].Key.Id], true);
            Commit([.. vertices, hole], hole.Key);
            SelectMany([outer, hole.Key]);
            Run("Combine");
            Test(Selected is { Type: Kind.Relation }, "Combining a courtyard selects its relation");
            var relation = Selected!.Value;
            Test(
                !Doc.Index.Shapes[hole.Key].IsArea && PickOverlay(new(500, 450)) != relation,
                "Courtyard stays open"
            );
            var boundary = new Point(480, 450);
            Test(PickOverlay(new(465, 450)) != relation, "Relation interior stays clear");
            Test(PickOverlay(new(480, 430)) != relation, "Member vertices remain editable");
            Test(PickOverlay(boundary) == relation, "Multipolygon outline is selectable");
            Select(null);
            Click(boundary, mods: KeyModifiers.Alt);
            Test(Selected == hole.Key, "Alt-click selects the member way");
            Click(boundary);
            Test(
                Selected == relation && Required<TagsPlugin>().tagForm != null,
                "Inspect relation tags from map"
            );
            sidebar.UpdateLayout();
            var roles = sidebar
                .GetVisualDescendants()
                .OfType<TextBox>()
                .Where(t => Equals(t.Watermark, "Role"))
                .ToArray();
            Test(
                roles.Any(t => t.Text == "outer") && roles.Any(t => t.Text == "inner"),
                "Show both member roles"
            );
            var inner = roles.Single(t => t.Text == "inner");
            var toggleMembers = sidebar
                .GetVisualDescendants()
                .OfType<Button>()
                .Single(b => Equals(ToolTip.GetTip(b), "Collapse members"));
            toggleMembers.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Test(!inner.IsEffectivelyVisible, "Collapse relation members");
            toggleMembers.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Test(inner.IsEffectivelyVisible, "Expand relation members");
            var outerRole = roles.Single(t => t.Text == "outer");
            var beforeRole = Doc.UndoCount;
            inner.Focus();
            inner.Text = "outer";
            outerRole.Focus();
            Test(
                outerRole.IsFocused
                    && Doc.Items[relation].Members.All(m => m.Role == "outer")
                    && PickOverlay(boundary) != relation,
                "Leaving a role saves it without losing the next field's focus"
            );
            outerRole.Text = "inner";
            outerRole.RaiseEvent(
                new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Avalonia.Input.Key.Enter }
            );
            Test(Doc.Items[relation].Members[0].Role == "inner", "Enter saves a second role");
            inner.Focus();
            Test(Doc.UndoCount == beforeRole + 2, "Focus loss after Enter does not save twice");
            Run("Undo");
            Run("Undo");
            Test(PickOverlay(boundary) == relation, "Undo restores the courtyard");
            Run("Undo");
            Test(
                Doc.Find(relation) == null && PickOverlay(boundary) != relation,
                "Undo removes relation hit target"
            );
            Run("Undo");
            Program.Log("Relation selection, courtyard, inspector and undo passed.");
        }
        void CheckSelectionDrag(Point start)
        {
            var selected = Selection.ToArray();
            var original = selected
                .SelectMany(key => Doc.Items[key].Nodes)
                .Distinct()
                .ToDictionary(id => id, id => Doc.Items[Key.N(id)].Position);
            var delta = new Point(30, 15);
            var undoCount = Doc.UndoCount;
            Click(start, drag: start + delta);
            Test(
                Camera.Center == cameraBeforeBox
                    && Selection.SequenceEqual(selected)
                    && Doc.UndoCount == undoCount + 1
                    && original.All(pair =>
                        (
                            Camera.Screen(Doc.Items[Key.N(pair.Key)].Position)
                            - Camera.Screen(pair.Value)
                            - delta
                        )
                            .ToVector()
                            .Length < 0.01
                    ),
                "Drag all selected vertices together in one edit"
            );
            Run("Undo");
            Test(
                Doc.State == squaredState
                    && original.All(pair => Doc.Items[Key.N(pair.Key)].Position == pair.Value),
                "Undo selection drag"
            );
            SelectMany(selected);
        }
        Click(new(570, 520), drag: new(430, 380));
        Test(
            Selection.SequenceEqual(squaredSelection) && Camera.Center == cameraBeforeBox,
            "Left drag replaces selection without panning"
        );
        CheckSelectionDrag(new(500, 450));
        Click(new(180, 330), drag: new(470, 370), mods: KeyModifiers.Shift);
        Test(Selection.Count == 2 && Selection.Contains(squaredSelection[0]), "Shift drag adds enclosed way");
        CheckSelectionDrag(new(250, 350));
        Click(new(250, 350));
        CheckSelectionDrag(new(250, 350));
        Program.Log("Dragging a selected line, area and group with undo passed.");
        Click(new(430, 380), drag: new(570, 520));
        var building = Doc.Items[squaredSelection[0]];
        PressMapKey(Avalonia.Input.Key.Delete);
        Test(
            Doc.Find(building.Key) == null
                && building.Nodes.All(id => !Doc.Index.Shapes.ContainsKey(Key.N(id))),
            "Delete way and all its vertices"
        );
        Run("Undo");
        Test(building.Nodes.All(id => Doc.Index.Shapes.ContainsKey(Key.N(id))), "Undo restores vertices");
        foreach (var tool in Drawing.All)
        {
            ActivateTool(tool);
            if (tool is Drawing.Way or Drawing.Area)
                Click(new(100, 100));
            if (tool is Drawing.Way or Drawing.Area)
                Test(PendingOperation is { CanCommit: false } && Unsaved, "Pending tool operation");
            var draft = Required<EditingPlugin>().Draft.ToArray();
            Click(new(300, 350), drag: new(340, 380), right: true);
            Test(
                Camera.Center != cameraBeforeBox
                    && ActiveTool == tool
                    && Required<EditingPlugin>().Draft.SequenceEqual(draft)
                    && Doc.State == squaredState
                    && featureMenu == null,
                $"Pan in {tool}"
            );
            if (PendingOperation != null)
            {
                Test(
                    !ActivateTool(Drawing.Select) && Required<EditingPlugin>().Draft.SequenceEqual(draft),
                    "Tool switch preserves unfinished work"
                );
                var zoom = Camera.Zoom;
                Camera.Zoom = Camera.EditingZoom - 1;
                View(false);
                Test(
                    !Camera.Overview
                        && ActiveTool == tool
                        && Required<EditingPlugin>().Draft.SequenceEqual(draft),
                    "Overview preserves draft"
                );
                Camera.Zoom = zoom;
                CancelTool();
            }
            Camera.Center = cameraBeforeBox;
            View();
        }
        FinishTool();
        Program.Log("Box selection, vertex deletion and right drag in every tool passed.");
        int count = Doc.Changes;
        Run("World");
        Test(Camera.Overview, "Switch to world");
        Click(new(300, 260));
        Test(Doc.Changes == count, "Cannot edit an overview tile");
        Camera.Zoom = Camera.EditingZoom;
        View();
        var prior = Camera.Center;
        Test(!Camera.Overview && toolbar.IsVisible, "Editable vectors at zoom 15.5");
        Required<NavigationPlugin>().Zoom(-0.1);
        Test(Camera.Overview && !toolbar.IsVisible, "Tile overview below zoom 15.5");
        Required<NavigationPlugin>().Zoom(0.1);
        Test(
            !Camera.Overview && toolbar.IsVisible && Camera.Center == prior && Doc.Changes == count,
            "Zooming back to editing preserves the document"
        );
        Program.Log("Zoom 15.5 vectors, 15.4 tiles and zoom back to editing passed.");
        Run("World");
        var target = Camera.World(new(480, 360));
        Click(new(480, 360), 2, mods: KeyModifiers.Shift);
        Test(
            !Camera.Overview && (Camera.Center - target).ToVector().Length < 0.001 && Doc.Changes == count,
            "Jump to edit from overview"
        );
        CheckMemberLookup();
        Program.Log("Editor interactions passed.");
    }

    void CheckMemberLookup()
    {
        var lookup = Downloads.Lookup;
        var online = Downloads.Live;
        var local = IsLocal;
        var center = Camera.Center;
        var zoom = Camera.Zoom;
        var target = Key.N(810000001);
        var relation = new Key(Kind.Relation, 810000002);
        var point = center + new Point(5000, 5000);
        var changes = Doc.Changes;
        Doc.Merge([new(relation, 1, default, [], new() { ["type"] = "route" }, [new(target, "stop")])]);
        void ClickMissing()
        {
            Select(relation);
            sidebar.UpdateLayout();
            var button = sidebar
                .GetVisualDescendants()
                .OfType<Button>()
                .Single(b => ToolTip.GetTip(b) is string tip && tip.StartsWith($"Load {target} "));
            if (!button.IsEnabled)
                throw new Exception("Missing member link disabled");
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        }
        try
        {
            IsLocal = false;
            Downloads.Live = true;
            var pending = new TaskCompletionSource<List<Feature>>();
            CancellationToken cancellation = default;
            Downloads.Lookup = (_, token) =>
            {
                cancellation = token;
                return pending.Task;
            };
            ClickMissing();
            Select(null);
            if (!cancellation.IsCancellationRequested)
                throw new Exception("Changing selection did not cancel the member lookup");
            pending.SetResult([]);
            pending = new TaskCompletionSource<List<Feature>>();
            ClickMissing();
            Downloads.Live = false;
            if (!cancellation.IsCancellationRequested || Doc.Find(target) != null || Camera.Center != center)
                throw new Exception("Pause did not cancel the member lookup");
            pending.SetResult([]);
            Downloads.Live = true;
            Downloads.Lookup = (key, _) => Task.FromResult<List<Feature>>([new(key, 1, point, [])]);
            ClickMissing();
            if (Selected != target || Camera.Center != point || Camera.Overview || Doc.Changes != changes)
                throw new Exception("Missing member was not loaded and selected at its location");
            Program.Log("Missing relation member lookup, navigation and cancellation passed.");
        }
        finally
        {
            Downloads.Lookup = lookup;
            Downloads.Live = online;
            IsLocal = local;
            Camera.Center = center;
            Camera.Zoom = zoom;
            Select(null);
            View(false);
        }
    }
}
