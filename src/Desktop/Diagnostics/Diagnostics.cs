using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AtlasForge;

partial class Editor
{
    public Window RunSmoke()
    {
        Width = 1440;
        Height = 900;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        ShowActivated = false;
        Position = new(-7000, -7000);
        loader.Live = false;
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
            loader.Live = !Program.Args.Contains("--offline");
            Opened += (_, _) =>
            {
                var watch = Stopwatch.StartNew();
                DispatcherTimer.Run(
                    () =>
                    {
                        if (Tiles.Total > 0 && Tiles.Ready == Tiles.Total || watch.Elapsed.TotalSeconds > 20)
                        {
                            Program.Log(
                                $"Overview {Tiles.Ready}/{Tiles.Total} at {Cam.Zoom:F2} in {watch.ElapsedMilliseconds} ms · {status.Text}"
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
            Cam.Zoom = 17.6;
            if (online)
                Cam.Center = Mercator.Project(48.8583, 2.2945);
            else
                d.Merge(Synthetic(stress ? 160 : 32));
            Program.Log($"Loaded and indexed {d.Items.Count:N0} objects in {sw.ElapsedMilliseconds} ms");
            sw.Restart();
            Replace(d, online ? "Live map" : "Benchmark", online);
            if (Program.Args.Contains("--imagery"))
            {
                backgrounds.Select(BackgroundMap.Satellite);
                SetOffset(new(1, -2));
            }
            if (Program.Args.Contains("--detail"))
            {
                Cam.Zoom = 18.4;
                View();
            }
            if (Program.Args.Contains("--wide"))
            {
                Cam.Zoom = Camera.EditingZoom;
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
                    Program.Log("Timeout " + status.Text);
                    Close();
                },
                TimeSpan.FromSeconds(35)
            );
        };
        Map.FrameTest = (w, h, error, capture) =>
        {
            if (showImagery && (imagery.Total == 0 || imagery.Ready < imagery.Total))
                return;
            if (Map.Draws == 0 || online && loader.Loaded.Count < 4)
                return;
            if (online && loader.Live)
            {
                if (showImagery)
                    Program.Log($"Imagery {imagery.Ready}/{imagery.Total}");
                ToggleLive();
                Program.Log($"Live · {loader.Loaded.Count} tiles, {Doc.Items.Count} features");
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
                    if (!showImagery)
                        Cam.Center += new Point(Math.Sin(times.Count * 0.1) * 1.5, 0.2);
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
                        if (!stress && !online)
                            await Exercise();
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

    async Task ExerciseKeybinds()
    {
        var original = keybindPath;
        keybindPath = Path.GetTempFileName();
        try
        {
            foreach (var reset in new[] { false, true })
            {
                var dialog = reset ? ShortcutDialog(null, null) : ShortcutDialog(Keybinds.Point, 0);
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
                    || !KeybindStore.Load(keybindPath)
                    || Keybinds.Point.Keys != (reset ? "N" : "J")
                )
                    throw new Exception("Shortcut persistence failed");
                if (ToolTip.GetTip(modes[(int)Tool.Point]) as string != Keybinds.Point.Tip)
                    throw new Exception("Shortcut tooltip did not refresh");
            }
            Program.Log("Keybind conflict, change, reload and reset passed.");
        }
        finally
        {
            File.Delete(keybindPath);
            keybindPath = original;
        }
    }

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

        if (local || loader.Live || Cam.Overview)
            return;
        var canvas = Map.Bounds;
        viewMenu.ShowAt(viewButton);
        await Task.Delay(100);
        if (!viewMenu.IsOpen || !backgrounds.IsEffectivelyVisible)
            throw new Exception("View menu did not open");
        var content = (Control)viewMenu.Content!;
        var toggles = content.GetVisualDescendants().OfType<CheckBox>().ToArray();
        var labels = toggles.Single(c => c.Content as string == "Labels");
        var nodes = toggles.Single(c => c.Content as string == "Nodes");
        labels.IsChecked = false;
        if (overlay.Names || !Map.Nodes)
            throw new Exception("Labels should only hide map text");
        nodes.IsChecked = false;
        if (Map.Nodes || !snap)
            throw new Exception("Hiding nodes should preserve snapping");
        if (EditorPreferences.Load(preferencesPath!) != new EditorPreferences(false, false, true))
            throw new Exception("Display toggles were not saved");
        var options = backgrounds.Children.OfType<Button>().ToArray();
        options.Last().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(100);
        if (!imagery.Active || !offsetReadout.IsEffectivelyVisible || Map.Bounds != canvas)
            throw new Exception("Satellite view or alignment failed");
        using (var image = new RenderTargetBitmap(new((int)content.Bounds.Width, (int)content.Bounds.Height)))
        {
            image.Render(content);
            image.Save("views.png");
        }
        viewMenu.Hide();
        viewMenu.ShowAt(viewButton);
        await Task.Delay(100);
        if (!showImagery || !viewMenu.IsOpen)
            throw new Exception("Reopening View lost the satellite selection");
        if (labels.IsChecked != false || nodes.IsChecked != false || overlay.Names || Map.Nodes)
            throw new Exception("Reopening View lost map display settings");
        labels.IsChecked = nodes.IsChecked = true;
        if (!overlay.Names || !Map.Nodes)
            throw new Exception("Restoring labels and nodes failed");
        options.First().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (imagery.Active || imageryCredit.IsVisible || offsetReadout.IsEffectivelyVisible)
            throw new Exception("Map only did not hide imagery and alignment");
        viewMenu.Hide();
        Program.Log("View menu, imagery selection and filtering passed.");
    }

    async Task ExerciseSettings()
    {
        await ExerciseViewMenu();
        await ExerciseKeybinds();
        foreach (var keys in new[] { false, true })
        {
            var dialog = SettingsDialog(keys);
            dialog.WindowStartupLocation = WindowStartupLocation.Manual;
            dialog.Position = new(-6900, -6900);
            dialog.ShowInTaskbar = dialog.ShowActivated = false;
            var closed = dialog.ShowDialog(this);
            if (sections.SelectedIndex != (keys ? keybindsIndex : 0))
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
                    .Single(c => c.Content as string == "Snap to existing nodes");
                toggle.IsChecked = false;
                if (
                    snap
                    || EditorPreferences.Load(preferencesPath!) != new EditorPreferences(true, true, false)
                )
                    throw new Exception("Snapping preference was not saved independently");
                toggle.IsChecked = true;
            }
            dialog.Close();
            await closed;
        }
        Program.Log("Settings navigation, reopening and preference saving passed.");
    }

    async void ExercisePresets()
    {
        preferencesPath = Path.GetTempFileName();
        try
        {
            await ExerciseSettings();
        }
        finally
        {
            File.Delete(preferencesPath);
            preferencesPath = null;
        }
        UseCatalog(await initialCatalog);
        var node = Doc.Node(Cam.Center);
        Commit([node], node.Key);
        var picker = new PresetPicker(catalog!, Doc.Find(node.Key)!, "point", null)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = new(-6900, -6900),
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        var result = picker.ShowDialog<Dictionary<string, string>?>(this);
        await Task.Delay(240);
        await picker.ExerciseSearch();
        var tags = await result ?? throw new Exception("Missing preset result");
        if (
            tags["amenity"] != "fast_food"
            || tags["name"] != "McDonald's"
            || tags["cuisine"] != "burger"
            || tags["brand:wikidata"] != "Q38076"
            || tags["opening_hours"] != "Mo-Su 06:00-23:00"
        )
            throw new Exception("Form edit failed");
        Commit([node with { Tags = tags }], node.Key);
        History(false);
        if (Doc.Find(node.Key)!.Tags.Count != 0)
            throw new Exception("Preset undo");
        History(true);
        if (Doc.Find(node.Key)!.Get("name") != "McDonald's")
            throw new Exception("Preset redo");
        Program.Log("Preset picker, brand search, changes and undo/redo passed.");
        closing = true;
        Close();
    }

    async void ExerciseStartup(object? sender, EventArgs args)
    {
        static void Check(bool ok, string message)
        {
            if (!ok)
                throw new Exception(message);
        }
        var dir = Directory.CreateTempSubdirectory("AtlasForge-view-");
        var path = viewPath = Path.Combine(dir.FullName, "view.json");
        try
        {
            Check(
                Cam.Overview && Cam.Zoom == Cam.WorldZoom && previousView == null,
                "First launch must show the world"
            );
            var target = Mercator.Project(-33.8688, 151.2093);
            Cam.Center = target;
            Cam.Zoom = 12.75;
            View();
            await Task.Delay(1550);
            Check(File.Exists(path), "Settled view was not saved");
            WorldMap();
            StartMap(false);
            Check(
                Cam.Overview && Cam.Zoom == 12.75 && (Cam.Center - target).ToVector().Length < 1e-6,
                "Restore tiled view"
            );
            Cam.Center = target + new Point(421, 79);
            Cam.Zoom = 18.35;
            View();
            var end = Cam.Center;
            WorldMap();
            SaveView();
            StartMap(true);
            Check(Cam.Overview && Cam.Zoom == Cam.WorldZoom, "Forced world startup");
            ReturnToEdit();
            Check(
                !Cam.Overview && Cam.Zoom == 18.35 && (Cam.Center - end).ToVector().Length < 1e-6,
                "Return from world"
            );
            local = true;
            Cam.Center = target;
            Cam.Zoom = 17;
            View();
            SaveView();
            local = false;
            StartMap(false);
            Check(
                !Cam.Overview && Cam.Zoom == 18.35 && (Cam.Center - end).ToVector().Length < 1e-6,
                "Restore edit after local file"
            );
            foreach (var bad in new[] { "broken", "{}", """{"Latitude":99,"Longitude":0,"Zoom":16}""" })
            {
                File.WriteAllText(path, bad);
                StartMap(false);
                Check(Cam.Overview && Cam.Zoom == Cam.WorldZoom, "Invalid view fallback");
            }
            Program.Log(
                "First launch, tile and edit restore, world override, local file and invalid view checks passed."
            );
        }
        finally
        {
            viewPath = null;
            File.Delete(path);
            dir.Delete();
        }
        closing = true;
        Close();
    }

    internal static IEnumerable<Feature> Synthetic(int radius)
    {
        long id = 1;
        var building = new Dictionary<string, string> { { "building", "yes" } };
        for (int i = -radius; i < radius; i++)
        for (int j = -radius; j < radius; j++)
        {
            var p = new Point(Mercator.World / 2 + i * 1.1, Mercator.World / 2 + j * 0.72);
            var first = id;
            foreach (var d in new Point[] { default, new(0.85, 0), new(0.85, 0.54), new(0, 0.54) })
                yield return new(Key.N(id++), 1, p + d, [], Feature.Empty);
            yield return new(
                new(Kind.Way, first),
                1,
                default,
                [first, first + 1, first + 2, first + 3, first],
                building
            );
        }
    }

    async Task Exercise()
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
        var pointer = new Pointer(55, PointerType.Mouse, true);
        var pressed = new PointerPointProperties(
            RawInputModifiers.LeftMouseButton,
            PointerUpdateKind.LeftButtonPressed
        );
        var released = new PointerPointProperties(
            RawInputModifiers.None,
            PointerUpdateKind.LeftButtonReleased
        );
        Point Root(Point p) => overlay.TranslatePoint(p, this)!.Value;
        void Click(Point p, int clicks = 1, Point? drag = null)
        {
            Press(
                overlay,
                new PointerPressedEventArgs(
                    overlay,
                    pointer,
                    this,
                    Root(p),
                    1,
                    pressed,
                    KeyModifiers.Shift,
                    clicks
                )
            );
            if (drag != null)
                Move(
                    overlay,
                    new PointerEventArgs(
                        PointerMovedEvent,
                        overlay,
                        pointer,
                        this,
                        Root(drag.Value),
                        2,
                        pressed,
                        KeyModifiers.Shift
                    )
                );
            Release(
                overlay,
                new PointerReleasedEventArgs(
                    overlay,
                    pointer,
                    this,
                    Root(drag ?? p),
                    3,
                    released,
                    KeyModifiers.Shift,
                    MouseButton.Left
                )
            );
        }
        void Test(bool value, string reason)
        {
            if (!value)
                throw new InvalidOperationException(reason);
        }
        Replace(new Document(), "UI checks", false);
        SetMode(Tool.Point);
        UpdateLayout();
        var canvas = Map.Bounds;
        Click(new(210, 210));
        UpdateLayout();
        Test(
            sidebar.IsVisible && Map.Bounds == canvas && overlay.Bounds == canvas,
            "Stable map on selection"
        );
        Test(Doc.Changes == 1, "Draw node");
        var name = tagForm!.Inputs["name"];
        int history = Doc.Undo.Count;
        name.Focus();
        name.Text = "UI";
        name.Text = "UI check";
        name.CaretIndex = 2;
        Test(tagForm.Raw.Text == "name=UI check", "Field to raw tags");
        await Task.Delay(UiMetrics.TagEditDelayMs + 150);
        Test(
            Doc.Items.Values.Single().Get("name") == "UI check" && Doc.Undo.Count == history + 1,
            "Apply one edit after a typing pause"
        );
        Test(tagForm.Inputs["name"] == name && name.CaretIndex == 2, "Preserve active field");
        name.Text = "After blur";
        tagForm.Raw.Focus();
        Test(Doc.Items.Values.Single().Get("name") == "After blur", "Immediate field blur");
        tagForm.Raw.Text = "name=UI check\nname=Duplicate";
        await Task.Delay(UiMetrics.TagEditDelayMs + 150);
        Test(!ApplyTags() && Doc.Items.Values.Single().Get("name") == "After blur", "Reject duplicate keys");
        tagForm.Raw.Text = "name=UI check\naddr:street=Main St\ncustom=a=b";
        Test(tagForm.Inputs["addr:street"].Text == "Main St", "Pasted address");
        tagForm.Inputs["addr:city"].Focus();
        Test(Doc.Items.Values.Single().Get("custom") == "a=b", "Apply raw tags on blur");
        tagForm.Inputs["addr:city"].Text = "Ankeny";
        Test(ApplyTags() && Doc.Items.Values.Single().Get("custom") == "a=b", "Keep custom tags");
        Test(Doc.Items.Values.Single().Get("name") == "UI check", "Tag editing");
        Click(new(210, 210), drag: new(290, 280));
        Test(
            (Cam.Screen(Doc.Items.Values.Single().Position) - new Point(290, 280)).ToVector().Length < 0.01,
            "Drag node"
        );
        SetMode(Tool.Area);
        Click(new(200, 400));
        Click(new(400, 400));
        Click(new(300, 500));
        Finish();
        Test(Doc.Items.Values.Any(f => f.Area), "Draw polygon");
        Test(sidebar.IsVisible, "Inspect newly drawn area");
        tagForm!.Raw.Text =
            "building=apartments\naddr:housenumber=2333\naddr:street=Southwest Plaza Parkway\naddr:city=Ankeny\naddr:state=IA\naddr:postcode=50023\nbuilding:levels=2\nroof:levels=1";
        if (catalog != null)
        {
            Test(tagForm.Inputs["building:levels"].Text == "2", "Apartment fields");
            tagForm.Inputs["building:levels"].Text = "3";
            await Task.Delay(UiMetrics.TagEditDelayMs + 150);
            Test(Doc.Find(Selected!.Value)!.Get("building:levels") == "3", "Apartment levels");
            UpdateLayout();
            using var inspectorImage = new RenderTargetBitmap(
                new((int)sidebar.Bounds.Width, (int)sidebar.Bounds.Height)
            );
            inspectorImage.Render(sidebar);
            inspectorImage.Save("inspector.png");
        }
        Click(new(300, 440));
        UpdateLayout();
        Test(Map.Bounds == canvas && overlay.Bounds == canvas, "Stable map on deselection");
        Test(Selected == null && !sidebar.IsVisible && !splitter.IsVisible, "Deselect inside area");
        Click(new(300, 400));
        Test(Selected?.Type == Kind.Way && sidebar.IsVisible, "Inspect area edge");
        SetMode(Tool.Way);
        Click(new(200, 350));
        Click(new(400, 350));
        Finish();
        Click(new(300, 350), 2);
        Test(Doc.Items.Values.Any(f => f.Nodes.Length == 3), "Insert vertex");
        History(false);
        Test(Doc.Items.Values.Any(f => f.Nodes.Length == 2), "Undo insertion");
        History(true);
        Test(Doc.Items.Values.Any(f => f.Nodes.Length == 3), "Redo insertion");
        var prior = Cam.Center;
        int count = Doc.Changes;
        WorldMap();
        Test(Cam.Overview, "Switch to world");
        Click(new(300, 260));
        Test(Doc.Changes == count, "Cannot edit an overview tile");
        ReturnToEdit();
        Test(!Cam.Overview && Cam.Center == prior, "Return from world");
        Cam.Zoom = 15.5;
        View();
        Test(!Cam.Overview && toolbar.IsVisible, "Editable vectors at zoom 15.5");
        Zoom(-0.1);
        Test(Cam.Overview && overviewBar.IsVisible, "Tile overview below zoom 15.5");
        ReturnToEdit();
        Test(
            !Cam.Overview && Cam.Zoom == 15.5 && Cam.Center == prior && Doc.Changes == count,
            "Restore wider editing view"
        );
        Program.Log("Zoom 15.5 vectors, 15.4 tiles, return to editing passed.");
        WorldMap();
        var target = Cam.World(new(480, 360));
        Click(new(480, 360), 2);
        Test(
            !Cam.Overview && (Cam.Center - target).ToVector().Length < 0.001 && Doc.Changes == count,
            "Jump to edit from overview"
        );
        Program.Log("Editor interactions passed.");
    }
}
