using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AtlasForge;

partial class SmokeEditor(PluginStore? supplied = null, PluginPreferences? preferences = null)
    : Editor(supplied, preferences)
{
    Downloader Downloads => Required<LivePlugin>().Downloads;
    Overview Tiles => Required<LivePlugin>().Tiles;

    (bool, NodeMode, bool) ReadPreferences()
    {
        var saved = new PluginPreferences(Preferences.Path);
        return (saved.Get("Labels", true), DisplayPlugin.ReadNodes(saved), saved.Get("Snap", true));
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
        if (Program.Args.Contains("--examples"))
        {
            Opened += async (_, _) => await CheckExamples();
            return this;
        }
        return RunBundledSmoke();
    }

    Window RunBundledSmoke()
    {
        Downloads.Live = false;
        if (Program.Args.Contains("--recovery-write") || Program.Args.Contains("--recovery-read"))
        {
            var folder = Directory.CreateDirectory("recovery").FullName;
            Required<FilesPlugin>().recoveryFolder = folder;
            Opened += async (_, _) => await ExerciseCrash(folder, Program.Args.Contains("--recovery-write"));
            return this;
        }
        if (Program.Args.Contains("--workflow"))
        {
            Opened += async (_, _) => await MeasureEditing();
            return this;
        }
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
        bool benchmark = Program.Args.Contains("--benchmark");
        bool sweep = benchmark && Program.Args.Contains("--sweep");
        var profile = benchmark && Program.Args.Contains("--profile-overlays") ? ProfileOverlays() : null;
        bool online = Program.Args.Contains("--live");
        if (benchmark && online)
            throw new ArgumentException("Use an offline extract for repeatable benchmarks.");
        var extract = benchmark ? Environment.GetEnvironmentVariable("ATLASFORGE_BENCHMARK_OSM") : null;
        var draws = benchmark ? MeasurePasses() : null;
        bool longPan = sweep && Program.Args.Contains("--long-pan");
        bool dragPan = sweep && Program.Args.Contains("--drag-pan");
        var samples = new FrameSamples(sweep, longPan, dragPan ? 600 : 240);
        Point? dragPosition = null;
        Point initialCenter = default;
        TimeSpan dragTime = default;
        long lastDrag = 0;
        var delays = new List<double>();
        int expectedMeshes = 0;
        HashSet<Cell>? viewport = null;
        bool firstDraw = true;
        long lastTick = 0;
        double longestGap = 0;
        void Tick()
        {
            long now = Stopwatch.GetTimestamp();
            longestGap = Math.Max(longestGap, Stopwatch.GetElapsedTime(lastTick, now).TotalMilliseconds);
            lastTick = now;
        }
        Opened += (_, _) =>
        {
            if (benchmark)
            {
                lastTick = Stopwatch.GetTimestamp();
                DispatcherTimer.Run(
                    () =>
                    {
                        Tick();
                        return viewport != null || Map.Scene.Count < expectedMeshes;
                    },
                    TimeSpan.FromMilliseconds(10)
                );
            }
            var d = LoadScene(online, stress, benchmark, extract);
            var sw = Stopwatch.StartNew();
            Replace(d, online ? "Live map" : "Benchmark", online);
            if (benchmark)
                PrepareWayInteraction();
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
            expectedMeshes = d.Index.Cells.Count();
            if (benchmark)
                viewport = d
                    .Index.Intersecting(Camera.View)
                    .Concat(d.Index.RelationShapes.Values.Where(s => s.Box.Intersects(Camera.View)))
                    .Select(s => s.Bucket)
                    .ToHashSet();
            var firstMesh = true;
            void MeshesReady()
            {
                if (Map.Scene.Count == 0)
                    return;
                if (firstMesh)
                {
                    Program.Log($"First meshes ready in {sw.ElapsedMilliseconds} ms");
                    firstMesh = false;
                }
                if (Map.Scene.Count < expectedMeshes)
                    return;
                Map.Updated -= MeshesReady;
                Program.Log($"All {Map.Scene.Count} meshes ready in {sw.ElapsedMilliseconds} ms");
            }
            Map.Updated += MeshesReady;
            DispatcherTimer.RunOnce(
                () =>
                {
                    throw new TimeoutException(
                        $"Smoke timed out after loading {Downloads.Loaded.Count} tiles. {Downloads.Error}"
                    );
                },
                TimeSpan.FromSeconds(longPan ? 120 : 35)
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
            if (Map.Scene.Count == 0 || Map.Draws == 0 || online && Downloads.Loaded.Count < 4)
                return;
            if (benchmark)
            {
                var elapsed = Stopwatch.GetElapsedTime(Program.Started).TotalMilliseconds;
                if (firstDraw)
                {
                    Program.Log($"First map draw {elapsed:F1} ms from Main");
                    firstDraw = false;
                }
                if (viewport != null && viewport.All(Map.Scene.ContainsKey))
                {
                    Program.Log($"Viewport complete {elapsed:F1} ms from Main");
                    viewport = null;
                }
                if (Map.Scene.Count < expectedMeshes)
                    return;
            }
            if (online && Downloads.Live)
            {
                if (Required<ImageryPlugin>().showImagery)
                    Program.Log(
                        $"Imagery {Required<ImageryPlugin>().imagery.Ready}/{Required<ImageryPlugin>().imagery.Total}"
                    );
                Run("Live");
                Program.Log($"Live · {Downloads.Loaded.Count} tiles, {Doc.Items.Count} features");
            }
            if (dragPosition is { } position)
            {
                Test(
                    (Camera.Screen(initialCenter) - position).ToVector().Length < 0.01,
                    "Rendered camera follows the last drag position"
                );
                delays.Add(Stopwatch.GetElapsedTime(lastDrag, Map.FrameStart).TotalMilliseconds);
            }
            if (!samples.Record(Map))
            {
                var delta = samples.NextPan(Camera.Scale);
                Dispatcher.UIThread.Post(() =>
                {
                    if (dragPan)
                    {
                        if (dragPosition == null)
                        {
                            initialCenter = Camera.Center;
                            dragPosition = Camera.Screen(initialCenter);
                            PressAt(dragPosition.Value, right: true);
                        }
                        // Simulate a mouse reporting several positions between frames.
                        var start = Stopwatch.GetTimestamp();
                        for (int i = 0; i < 4; i++)
                        {
                            dragPosition -= delta * Camera.Scale / 4;
                            lastDrag = Stopwatch.GetTimestamp();
                            DragTo(dragPosition.Value, right: true);
                        }
                        dragTime += Stopwatch.GetElapsedTime(start);
                        return;
                    }
                    if (!Required<ImageryPlugin>().showImagery)
                        Camera.Center += delta;
                    View();
                });
                return;
            }
            profile?.Invoke();
            fillComparison?.Report();
            if (benchmark)
                Program.Log($"Longest UI timer gap during load {longestGap:F1} ms (10 ms timer)");
            samples.Report(Map, w, h, error, draws);
            var pixels = capture();
            Map.FrameTest = null;
            Dispatcher.UIThread.Post(() =>
            {
                if (dragPosition is { } end)
                {
                    delays.Sort();
                    Program.Log(
                        $"Last drag to draw start p50/p95 {delays[delays.Count / 2]:F2}/{delays[delays.Count * 95 / 100]:F2} ms"
                    );
                    if (Program.Args.Contains("--render-stats"))
                        CheckMovingStats();
                    ReleaseAt(end, right: true);
                    Test((Camera.Center - initialCenter).ToVector().Length < 0.001, "Pan returns to origin");
                    Program.Log(
                        $"Right-button pan returned to origin. Input time {dragTime.TotalMilliseconds:F2} ms."
                    );
                }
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
                        if (benchmark)
                        {
                            if (Program.Args.Contains("--render-stats"))
                                await CheckStationaryFrameRate();
                            closing = true;
                            Close();
                            return;
                        }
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

    string Stat(string label)
    {
        var stats = this.GetVisualDescendants().OfType<RenderingStats>().Single();
        var title = stats.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == label);
        return ((TextBlock)((Grid)title.Parent!).Children[1]).Text!;
    }

    int FrameRate(string label)
    {
        var rate = Stat(label);
        if (rate.EndsWith(" FPS") && int.TryParse(rate.AsSpan(0, rate.Length - 4), out int fps))
            return fps;
        throw new InvalidOperationException($"Expected a numeric {label} rate, got '{rate}'");
    }

    void CheckMovingStats()
    {
        Test(FrameRate("Map") > 0 && FrameRate("Window") > 0, "Map and window FPS while dragging");
        Test(Stat("Peak map gap").EndsWith(" ms"), "Peak frame gap while dragging");
        Test(Stat("Input → draw").EndsWith(" ms"), "Input latency while dragging");
        Program.Log(
            $"Pan overlay: map {Stat("Map")}, window {Stat("Window")}, peak gap {Stat("Peak map gap")}, input to draw {Stat("Input → draw")}."
        );
    }

    async Task CheckStationaryFrameRate()
    {
        // Wait for a full sampling window after the last pan.
        long frames = Map.FrameCount;
        await Task.Delay(UiMetrics.StatusIntervalMs * 2 + 100);
        // A compositor can suspend callbacks for an occluded, stationary window.
        var rate = FrameRate("Window");
        Test(Map.FrameCount == frames, "Sampling FPS should not redraw a stationary map");
        Test(FrameRate("Map") == 0, "Idle map FPS");
        Test(Stat("Peak map gap") == "—" && Stat("Input → draw") == "—", "Idle map timings clear");
        Program.Log($"Stationary map: window {rate} FPS with no GL redraws.");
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
        for (int i = 0; i < ImageryLayer.TileCacheSize; i++)
            layer.Store(new Raster(16, 200 + i, 100), new RenderTargetBitmap(new(1, 1)));
        camera.Center = first.Bounds.Center;
        layer.Update(camera, true, false, default);
        if (
            layer.Ready != 1
            || layer.Images[first] != original
            || layer.Images.Count > ImageryLayer.TileCacheSize + 1
        )
            throw new Exception("Panning back lost cached imagery or exceeded the cache budget.");
        Program.Log("Offline imagery reuse after panning passed.");
    }

    /// <summary>Checks map display choices, imagery alignment and filtering.</summary>
    async Task ExerciseViewMenu()
    {
        static void Click(Button button) =>
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var sample = new ViewChoices<int>(
            "Layouts",
            0,
            Enumerable
                .Range(0, 20)
                .Select(i => (i, $"Layout {i}", $"Workspace {i}", (bool?)(i == 8)))
                .ToArray()
        );
        var filter = sample.Children.OfType<TextBox>().Single();
        var list = (StackPanel)sample.Children.OfType<ScrollViewer>().Single().Content!;
        var original = list.Children.Cast<Grid>().ToArray();
        var favorite = original[0];
        filter.Text = "workspace 17";
        var match = list.Children.Cast<Grid>().Single(r => r.IsVisible);
        var star = (Button)match.Children[1];
        Click(star);
        if (sample.Selected != 0 || list.Children[0] != favorite || list.Children[1] != match)
            throw new Exception("Starring a filtered layout changed selection or lost favorite order");
        Click((Button)match.Children[0]);
        filter.Text = "";
        Click(star);
        if (
            sample.Selected != 17
            || !list.Children.SequenceEqual(original)
            || list.Children.Any(r => !r.IsVisible)
        )
            throw new Exception("Clearing the filter or unpinning lost the selection or layout order");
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
        var plugin = Required<ImageryPlugin>();
        var options = plugin.backgrounds.GetLogicalDescendants().OfType<Button>().ToArray();
        Button Find(string label) =>
            options.Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == label);
        var mapOnly = Find("Map only");
        var satelliteButton = Find("Esri World Imagery");
        var favoriteButton = options.Single(b => b != mapOnly && b != satelliteButton);
        bool SavedStar() =>
            new PluginPreferences(Preferences.Path)
                .Get(ImageryPlugin.FavoritesPreference, Array.Empty<string>())
                .Contains(nameof(ImageryPlugin.BackgroundMap.Satellite));
        var wasStarred = SavedStar();
        var initial = plugin.backgrounds.Selected;
        Click(favoriteButton);
        if (SavedStar() == wasStarred || plugin.backgrounds.Selected != initial)
            throw new Exception("Starring imagery changed the active source or was not saved");
        Click(favoriteButton);
        if (SavedStar() != wasStarred)
            throw new Exception("Imagery favorite was not restored");
        ImageryPlugin.BackgroundMap ReloadBackground() =>
            ImageryPlugin.SavedBackground(new PluginPreferences(Preferences.Path));
        Click(satelliteButton);
        if (ReloadBackground() != ImageryPlugin.BackgroundMap.Satellite)
            throw new Exception("Satellite selection was not saved");
        if (plugin.offsetReadout.IsEffectivelyVisible)
            throw new Exception("Alignment should start collapsed");
        Click(
            content
                .GetLogicalDescendants()
                .OfType<Button>()
                .Single(b =>
                    b.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == "Align imagery")
                )
        );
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
        Click(mapOnly);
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
            p.Dock(
                "probe.results",
                "Results",
                DockSide.Right,
                _ => Ui.Note("Results"),
                initiallyFloating: true,
                floatingSize: new(420, 360),
                floatingPosition: new(80, 64)
            );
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
            p.MeshBuilder("broken", (_, _) =>
                throw new InvalidOperationException("Leaked mesh registration")
            );
            p.ValidationRule("broken", (_, _) => []);
            p.On(EditorEvent.Starting, _ => throw new InvalidOperationException("Expected startup failure"));
        }
    }

    /// <summary>Checks the base window, plugin restart prompt and saved preferences.</summary>
    async Task ExerciseSettings()
    {
        await ExercisePluginWindows();
        CheckDownloadErrors();
        ExerciseImageryCache();
        await ExerciseViewMenu();
        await ExerciseKeybinds();
        CheckSearchShortcut();
        await ExerciseSearch();
        await ExercisePreferences();
    }

    void CheckDownloadErrors()
    {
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
    }

    void CheckSearchShortcut()
    {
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
    }

    void CheckDisplayPreferences(Window dialog, bool reopening)
    {
        sections.SelectedIndex = pageIndices["display"];
        dialog.UpdateLayout();
        var labels = dialog
            .GetVisualDescendants()
            .OfType<CheckBox>()
            .Single(c => c.Content as string == "Labels");
        var choices = dialog.GetVisualDescendants().OfType<NodeChoice>().ToDictionary(c => c.Mode);
        var rendering = dialog
            .GetVisualDescendants()
            .OfType<CheckBox>()
            .Single(c => c.Content as string == "Rendering statistics");
        var stats = this.GetVisualDescendants().OfType<RenderingStats>().Single();
        bool SavedStats() => new PluginPreferences(Preferences.Path).Get("display.renderingStats", false);
        NodeMode CheckedMode() => choices.Values.Single(c => c.IsChecked == true).Mode;
        if (
            choices.Count != 4
            || dialog.GetVisualDescendants().OfType<NodePreview>().Count(c => c.Bounds.Width > 0) != 4
        )
            throw new Exception("Missing node mode cards or previews");
        if (!reopening)
        {
            if (stats.IsVisible || rendering.IsChecked != false || SavedStats())
                throw new Exception("Rendering statistics should default to off");
            if (CheckedMode() != NodeMode.Adaptive)
                throw new Exception("Adaptive should be selected by default");
            using var preview = new RenderTargetBitmap(
                new((int)dialog.ClientSize.Width, (int)dialog.ClientSize.Height)
            );
            preview.Render(dialog);
            preview.Save("display.png");
            rendering.IsChecked = true;
            UpdateLayout();
            if (!stats.IsVisible || stats.IsHitTestVisible || !SavedStats() || stats.Bounds.Width <= 0)
                throw new Exception("Rendering statistics must be visible, click-through and saved");
            labels.IsChecked = false;
            if (
                Required<DisplayPlugin>().labelsLayer.Names
                || Required<DisplayPlugin>().Nodes != NodeMode.Adaptive
            )
                throw new Exception("Labels should only hide map text");
            var display = GetService<IVertexDisplay>()
                ?? throw new Exception("Missing vertex display service");
            foreach (var mode in new[] { NodeMode.Always, NodeMode.OnHover, NodeMode.Hidden })
            {
                choices[mode].IsChecked = true;
                if (
                    CheckedMode() != mode
                    || display.NodeDetail(16) != (mode == NodeMode.Always ? 1d : (double?)null)
                    || display.ShowHoverHandles != (mode != NodeMode.Hidden)
                    || Required<DisplayPlugin>().Nodes != mode
                    || ReadPreferences().Item2 != mode
                )
                    throw new Exception("Node display mode was not saved");
            }
            if (Required<DisplayPlugin>().Nodes != NodeMode.Hidden || !Preferences.Get("Snap", true))
                throw new Exception("Hiding nodes should preserve snapping");
            if (ReadPreferences() != (false, NodeMode.Hidden, true))
                throw new Exception("Display toggles were not saved");
            return;
        }
        if (
            labels.IsChecked != false
            || CheckedMode() != NodeMode.Hidden
            || Required<DisplayPlugin>().labelsLayer.Names
            || Required<DisplayPlugin>().Nodes != NodeMode.Hidden
        )
            throw new Exception("Reopening Settings lost map display settings");
        if (rendering.IsChecked != true || !stats.IsVisible)
            throw new Exception("Reopening Settings lost rendering statistics");
        rendering.IsChecked = false;
        if (stats.IsVisible || SavedStats())
            throw new Exception("Disabling rendering statistics failed");
        Program.Log("Rendering statistics default, persistence and visibility passed.");
        labels.IsChecked = true;
        choices[NodeMode.Adaptive].IsChecked = true;
        if (
            !Required<DisplayPlugin>().labelsLayer.Names
            || Required<DisplayPlugin>().Nodes != NodeMode.Adaptive
        )
            throw new Exception("Restoring labels and nodes failed");
    }

    async Task ExercisePreferences()
    {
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
                if (!keys && i == pageIndices["plugins"])
                {
                    using var screenshot = new RenderTargetBitmap(
                        new((int)dialog.ClientSize.Width, (int)dialog.ClientSize.Height)
                    );
                    screenshot.Render(dialog);
                    screenshot.Save("plugins.png");
                    var disclosure = dialog
                        .GetVisualDescendants()
                        .OfType<Button>()
                        .First(b =>
                            Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Details for ")
                            == true
                        );
                    var checkbox = ((Grid)disclosure.Parent!).Children.OfType<CheckBox>().Single();
                    var enabled = checkbox.IsChecked;
                    var content = (Grid)disclosure.Content!;
                    Test(
                        disclosure.Bounds.Width > checkbox.Bounds.Width * 10,
                        "Full-width plugin details button"
                    );
                    void ToggleDetails(double angle)
                    {
                        disclosure.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        dialog.UpdateLayout();
                        Test(
                            checkbox.IsChecked == enabled
                                && content.Children.Last()
                                    is Control { RenderTransform: Avalonia.Media.RotateTransform rotation }
                                && rotation.Angle == angle,
                            "Plugin disclosure direction"
                        );
                    }
                    ToggleDetails(0);
                    screenshot.Render(dialog);
                    screenshot.Save("plugins-expanded.png");
                    ToggleDetails(-90);
                }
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
                if (Preferences.Get("Snap", true) || ReadPreferences() != (true, NodeMode.Adaptive, false))
                    throw new Exception("Snapping preference was not saved independently");
                toggle.IsChecked = true;
            }
            CheckDisplayPreferences(dialog, keys);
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
        await Required<PresetsPlugin>().Published;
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
            await ExerciseRecovery(dir.FullName);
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

    async Task ExerciseRecovery(string folder)
    {
        Required<FilesPlugin>().recoveryFolder = folder;
        Camera.Center = Mercator.Project(48, 2);
        Camera.Zoom = 18;
        Replace(new Document(), "Test map", false);
        var node = Doc.Node(Camera.Center);
        Commit([node], node.Key);
        for (var i = 0; i < 100 && !Directory.EnumerateFiles(folder, "*.afsession").Any(); i++)
            await Task.Delay(50);
        var snapshot = Directory.GetFiles(folder, "*.afsession").Single();
        // Simulate another editor exiting without its close notification.
        var interrupted = Path.Combine(folder, "interrupted.afsession");
        File.Copy(snapshot, interrupted);
        MarkSaved([.. Doc.UnsavedChanges], "Saved map");
        if (File.Exists(snapshot))
            throw new Exception("Full save retained a recovery copy.");
        Replace(new Document(), "Empty", false);
        var restore = RunAsync("files.recover");
        var dialog = OwnedWindows.Single(w => w.Title == "Recover session");
        var button = dialog
            .GetVisualDescendants()
            .OfType<Button>()
            .Single(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Restore"));
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (
            !await restore
            || !Doc.Dirty
            || DocumentName != "Test map"
            || Selected != node.Key
            || !IsLocal
            || Doc.UndoCount != 1
            || Doc.Find(node.Key)?.Position != node.Position
        )
            throw new Exception("Failed to restore the interrupted session.");
        MarkSaved([.. Doc.UnsavedChanges], "Restored map");
        if (File.Exists(interrupted))
            throw new Exception("Saved recovery copy was offered again.");
        Program.Log("Periodic snapshot, session restoration and save cleanup passed.");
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
        await CheckBuildingSearch();
        CheckSearchHistory();
        await WatchBenches();
        var (bench, named, count) = await LoadMatchingBenches();
        await CheckGroupEdit(bench, named);
        CheckSelectionAcrossZoom(count);
        await CheckSearchCancellation(bench, count);
    }

    LocalSearchDialog OpenSearch()
    {
        var key = new KeyEventArgs { Key = Avalonia.Input.Key.F, KeyModifiers = KeyModifiers.Control };
        if (!DispatchShortcut(ShortcutScope.Map, key))
            throw new Exception("Ctrl+F did not open local search.");
        var search = OwnedWindows.OfType<LocalSearchDialog>().Single();
        search.UpdateLayout();
        return search;
    }

    static async Task SubmitSearch(LocalSearchDialog dialog, string query)
    {
        dialog.query.Text = query;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        dialog.Closed += (_, _) => done.TrySetResult();
        dialog.submit.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    async Task CheckBuildingSearch()
    {
        var expected = Doc.Items.Values.Where(f => f.Get("building") == "yes").Select(f => f.Key).ToHashSet();
        var dialog = OpenSearch();
        if (dialog.keep.IsChecked != false)
            throw new Exception("Keep searching must start off.");
        await SubmitSearch(dialog, "building=yes");
        if (expected.Count == 0 || !expected.SetEquals(Selection))
            throw new Exception("Local tag search returned the wrong buildings.");
        Program.Log($"Ctrl+F selected all {Selection.Count} matching buildings.");
        CheckNodeIcons();
        CheckLabelReset();
        CheckSelectionOverlay();
        Select(null);
    }

    void CheckSearchHistory()
    {
        var draft = OpenSearch();
        if (draft.query.Text != "building=yes")
            throw new Exception("Local search did not restore the last query.");
        draft.query.Text = "name~";
        draft.mode.SelectedIndex = (int)SelectionMode.Keep;
        draft.Close();
        var reopened = OpenSearch();
        if (reopened.query.Text != "name~" || reopened.mode.SelectedIndex != (int)SelectionMode.Keep)
            throw new Exception("Local search lost the draft or selection mode.");
        reopened.recent.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var menu = reopened.menu;
        if (!menu.IsOpen || reopened.recent.Bounds.Width == 0)
            throw new Exception("Search history dropdown did not open.");
        var item = menu.Items.OfType<MenuItem>().First();
        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        if (reopened.query.Text != "building=yes" || reopened.mode.SelectedIndex != 0 || Selection.Count != 0)
            throw new Exception("Search history did not restore the query and mode without selecting.");
        menu.Hide();
        reopened.Close();
        Program.Log("Local search draft, selection mode and history dropdown passed.");
    }

    async Task WatchBenches()
    {
        var live = OpenSearch();
        if (live.keep.IsChecked != false)
            throw new Exception("A stopped search was still active.");
        live.keep.IsChecked = true;
        await SubmitSearch(live, "type:node amenity=bench");
    }

    async Task<(Feature Bench, Feature Named, TextBlock Count)> LoadMatchingBenches()
    {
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
        return (bench, named, count);
    }

    async Task CheckGroupEdit(Feature bench, Feature named)
    {
        UpdateLayout();
        var multiple = this.GetVisualDescendants().OfType<MultiTagForm>().Single();
        if (Required<TagsPlugin>().tagForm != null)
            throw new Exception("Single-feature editor appeared for a group.");
        var fields = multiple.GetVisualDescendants().OfType<TextBox>().ToArray();
        var mixed = fields.Single(f => ToolTip.GetTip(f) as string == "name");
        await CheckMixedName(mixed);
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
    }

    async Task CheckMixedName(TextBox mixed)
    {
        if (!string.IsNullOrEmpty(mixed.Text) || mixed.Watermark != "Multiple values")
            throw new Exception("Partially tagged selection needs a mixed value.");
        if (mixed.InnerRightContent is not Button choose)
            throw new Exception("Missing mixed-value dropdown button.");
        choose.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (Avalonia.Controls.Primitives.FlyoutBase.GetAttachedFlyout(mixed) is not MenuFlyout values)
            throw new Exception("Missing mixed-value menu.");
        await Task.Delay(100);
        var value = values.Items.OfType<MenuItem>().First();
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
    }

    void CheckSelectionAcrossZoom(TextBlock count)
    {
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
    }

    async Task CheckSearchCancellation(Feature bench, TextBlock count)
    {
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

    void CheckLabelReset()
    {
        using var cache = new LabelCache(Surface, Avalonia.Media.Brushes.White);
        var map = new MapRenderer();
        var camera = map.Camera;
        camera.Zoom = 18;
        camera.Size = new(400, 300);
        var old = new Label(Key.N(2), camera.Center, "Previous", 0);
        var preferred = new Label(Key.N(1), camera.Center, "Next", 0);
        map.Scene[default] = new Mesh(camera.View, [], [], [], [old]);
        if (cache.Place(camera, map).Single() != old)
            throw new Exception("Initial label missing.");
        // A new document can reuse the same feature IDs. No old placement should win a collision.
        cache.Reset(camera, true, DocumentLifetime, map.Scene.Count);
        map.Scene[default] = map.Scene[default] with { Labels = [old, preferred] };
        if (cache.Place(camera, map).Single() != preferred || cache.SizeOf(preferred.Text).Width <= 0)
            throw new Exception("Label placement survived a document reset.");
        Program.Log("Label cache reset passed.");
    }

    static void CheckNodeIcons()
    {
        using var icons = new NodeIcons(() => null);
        using var renderer = new PinRenderer();
        var symbols = typeof(NodeIcons)
            .Assembly.GetManifestResourceNames()
            .Where(n =>
                n.StartsWith("AtlasForge.Icons.", StringComparison.Ordinal)
                && n.EndsWith(".svg", StringComparison.Ordinal)
            )
            .Order()
            .ToArray();
        using var bitmap = new RenderTargetBitmap(new(320, 40 * ((symbols.Length + 7) / 8)));
        using (var dc = bitmap.CreateDrawingContext())
        {
            dc.DrawRectangle(AtlasForge.Theme.Deep, null, new Rect(bitmap.Size));
            for (int i = 0; i < symbols.Length; i++)
            {
                var anchor = new Point(20 + i % 8 * 40, 32 + i / 8 * 40);
                var key = Key.N(i);
                if (
                    !icons.Place(key, anchor)
                    || icons.Place(Key.N(-1), anchor + new Point(4, 9))
                    || icons.Hit(anchor - new Point(0, 15)) != key
                    || icons.Hit(anchor - new Point(0, 3)) != key
                    || icons.Hit(anchor + new Point(0, 3)) != null
                )
                    throw new Exception("Node pin placement or picking failed.");
                renderer.DrawPin(dc, symbols[i]["AtlasForge.Icons.".Length..^4], anchor, i == 0);
            }
        }
        var map = new MapRenderer();
        var camera = map.Camera;
        camera.Size = new(400, 300);
        camera.Center = new(40, 40);
        camera.Zoom = 18;
        var node = new Feature(Key.N(7), 1, camera.Center, [], new() { ["amenity"] = "bench" });
        var shape = new Shape(node, [node.Position], new Rect(node.Position, default(Size)));
        map.Scene[default] = NodeIcons.Build(default, [shape], s => Cartography.Default(s, default), []);
        icons.Update(map);
        long version = icons.ReplacementVersion;
        camera.Center += new Point(10, 0);
        icons.Update(map);
        if (
            icons.ReplacementVersion != version
            || icons.Hit(new(160, 135)) != node.Key
            || icons.Hit(new(200, 135)) != null
        )
            throw new Exception("Panning did not translate cached pin hit tests");
        map.Clear();
        if (icons.Update(map) || icons.Hit(new(160, 135)) != null)
            throw new Exception("Stale pin survived clearing the scene");
        CheckPinSprites(renderer);
        bitmap.Save("node-icons.png");
        Program.Log($"Rendered and hit tested {symbols.Length} node icons.");
    }

    static unsafe void CheckPinSprites(PinRenderer renderer)
    {
        const int side = 80;
        byte[] Sample(double scale, bool active, bool cached)
        {
            using var bitmap = new RenderTargetBitmap(new(side, side));
            using (var dc = bitmap.CreateDrawingContext())
            using (dc.PushTransform(Avalonia.Matrix.CreateScale(scale, scale)))
            {
                // Both coordinates fall exactly on the atlas's subpixel grid.
                var anchor = new Point(40.375, 64.875) / scale;
                const string symbol = "temaki-bench";
                if (cached)
                {
                    var key = Key.N(1);
                    // Multi-selection uses the cached active artwork. Single selection stays vector.
                    renderer.Draw(
                        dc,
                        [(new NodeIcon(key, default, symbol, 0), anchor)],
                        default,
                        new Size(side / scale, side / scale),
                        scale,
                        active ? [key, Key.N(2)] : [],
                        null
                    );
                }
                else
                    renderer.DrawPin(dc, symbol, anchor, active);
            }
            var pixels = new byte[side * side * 4];
            fixed (byte* data = pixels)
                bitmap.CopyPixels(new PixelRect(0, 0, side, side), (IntPtr)data, pixels.Length, side * 4);
            return pixels;
        }
        foreach (double scale in new[] { 1, 1.25, 2, 1 })
        foreach (bool active in new[] { false, true })
        {
            var reference = Sample(scale, active, false);
            var cached = Sample(scale, active, true);
            long error = 0;
            for (int i = 0; i < reference.Length; i++)
                error += Math.Abs(reference[i] - cached[i]);
            if (error > 2000 || !cached.AsSpan().ContainsAnyExcept((byte)0))
                throw new Exception(
                    $"Pin sprite mismatch at {scale}x, active={active}, absolute error={error}"
                );
        }
        Program.Log("Pin sprite and vector comparison at 100%, 125% and 200% passed.");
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
                // The selection dashes sit outside the wall and may skip the corner itself.
                var pixels = new uint[32 * 32];
                fixed (uint* ptr = pixels)
                    bitmap.CopyPixels(
                        new PixelRect((int)point.X - 16, (int)point.Y - 16, 32, 32),
                        (IntPtr)ptr,
                        pixels.Length * 4,
                        32 * 4
                    );
                if (!pixels.AsSpan().ContainsAnyExcept(0u))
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
        CheckIcons();
        ExerciseDraftHistory();
        await ExerciseAdvancedEdits();
        await ExerciseBuildingTools();
        ExerciseBuildingShortcuts();
        ExerciseRectangles();
        ExerciseSquaredAreas();
        await ExerciseInspector();
        await ExerciseMapLabels();
        await ExerciseSnapping();
        ExerciseSplitAndCombine();
        CheckPointHighlights();
        CheckWayHighlights();
        var squared = ExerciseSquaring();
        CheckRelationSelection(squared.Selection[0]);
        ExerciseSelection(squared.State, squared.Selection);
        ExerciseNavigation();
        CheckMemberLookup();
        Program.Log("Editor interactions passed.");
    }

    static void CheckIcons()
    {
        const string iconPrefix = "AtlasForge.Icons.";
        foreach (string resource in typeof(IconAssets).Assembly.GetManifestResourceNames())
        {
            if (
                resource.StartsWith(iconPrefix, StringComparison.Ordinal)
                && resource.EndsWith(".svg", StringComparison.Ordinal)
            )
                IconAssets.Geometry(resource[iconPrefix.Length..^4]);
        }
    }

    void CheckMemberLookup()
    {
        var lookup = Downloads.Lookup;
        var online = Downloads.Live;
        var local = IsLocal;
        var center = Camera.Center;
        var zoom = Camera.Zoom;
        var target = Key.N(810000001);
        var other = Key.N(810000003);
        var relation = new Key(Kind.Relation, 810000002);
        var point = center + new Point(5000, 5000);
        var changes = Doc.Changes;
        Doc.Merge([
            new(
                relation,
                1,
                default,
                [],
                new() { ["type"] = "route" },
                [new(target, "stop"), new(other, "stop")]
            ),
        ]);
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
            IsLocal = true;
            Downloads.Live = false;
            View(false);
            Select(relation);
            sidebar.UpdateLayout();
            var links = sidebar
                .GetVisualDescendants()
                .OfType<Button>()
                .Where(b => Equals(ToolTip.GetTip(b), "This map source cannot load missing members."))
                .ToArray();
            Test(links.Length == 2 && links.All(b => !b.IsEnabled), "Disable missing members for local data");
            Doc.Merge([new(other, 1, point, [], new() { ["name"] = "Park stop" })]);
            Test(
                links.Count(b => b.IsEnabled) == 1
                    && links.Any(b => b.Content?.ToString()?.Contains("Park stop") == true),
                "Refresh a missing member in place after a merge"
            );
            Run("Live");
            Test(
                links.All(b => b.IsEnabled),
                "Enabling Live refreshes the current relation without reselection"
            );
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
            if (
                Selected != target
                || (Camera.Screen(point) - MapViewport.Center).ToVector().Length > 2
                || Camera.Overview
                || Doc.Changes != changes
            )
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
