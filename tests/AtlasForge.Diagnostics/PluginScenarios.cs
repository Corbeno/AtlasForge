using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AtlasForge;

partial class SmokeEditor
{
    async Task ExercisePluginWindows()
    {
        var scratch = Directory.CreateTempSubdirectory("AtlasForge-plugins-");
        try
        {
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
            await ExerciseIndividualPlugins(Isolated);
            await CheckEarlyDocument(Isolated());
            CheckProviderSelection(Isolated, scratch.FullName);
            CheckFailedSource(Isolated());
            CheckDockRestart(scratch.FullName);
            await ExerciseDisabledShell(Isolated());
        }
        finally
        {
            scratch.Delete(true);
        }
    }

    sealed class EarlyDocument : IAtlasPlugin
    {
        public bool Built;

        public void Configure(PluginBuilder p)
        {
            p.On(EditorEvent.Starting, e =>
            {
                var node = e.Doc.Node(Mercator.Project(0, 0));
                e.Doc.Merge([node]);
                e.Map.Rebuild(e.Doc.Index);
            });
            p.On(EditorEvent.Ready, e =>
            {
                var cell = e.Doc.Index.Cells.Single();
                Built = e.Map.BuildMesh(cell, e.Doc.Index.CellShapes(cell)).Lines.Length > 0;
            });
        }
    }

    static async Task CheckEarlyDocument(PluginStore store)
    {
        foreach (var item in store.Entries)
            item.Enabled = item.Id == "vector-map";
        var probe = new EarlyDocument();
        var entry = new PluginEntry("early", "Early document", () => probe);
        store.Entries.Insert(0, entry);
        var editor = new Editor(store);
        try
        {
            for (int i = 0; i < 200 && editor.Map.Scene.Count == 0; i++)
                await Task.Delay(10);
            if (!probe.Built || editor.Map.Scene.Values.Single().Lines.Length == 0 || entry.Error != null)
                throw new InvalidOperationException($"Early mesh initialization failed. {entry.Error}");
            Program.Log("Starting rebuild and pre-VectorMap Ready preview passed.");
        }
        finally
        {
            editor.Close();
        }
    }

    sealed class NearbyPoint : IAtlasPlugin, ISnappingService, IAreaStyle
    {
        public int Lookups;

        public void Configure(PluginBuilder p)
        {
            p.Service<ISnappingService>(this);
            p.Service<IAreaStyle>(this);
        }

        public double Inset(double zoom) => throw new InvalidOperationException("Faulty inset");

        public SnapHit? Find(Document document, SnapQuery query)
        {
            Lookups++;
            var node = document.Find(Key.N(2))!;
            return new(node.Key, node.Position);
        }
    }

    static void CheckProviderSelection(Func<PluginStore> isolated, string folder)
    {
        var original = Environment.GetEnvironmentVariable("ATLASFORGE_DATA");
        Environment.SetEnvironmentVariable("ATLASFORGE_DATA", folder);
        try
        {
            foreach (var second in new[] { false, true })
            {
                var store = isolated();
                foreach (var entry in store.Entries)
                    entry.Enabled =
                        entry.Id is "editing" or "shortcuts" or "navigation"
                        || second && entry.Id == "snapping";
                var provider = new NearbyPoint();
                if (second)
                {
                    var entry = new PluginEntry("nearby", "Nearby point", () => provider);
                    entry.Manifest.Capabilities.Add("atlas.snapping", new Version(1, 0, 0));
                    entry.Manifest.Capabilities.Add("atlas.area-style", new Version(1, 0, 0));
                    store.Entries.Add(entry);
                    Test(store.SelectProvider("atlas.snapping", entry) == null, "Pin a snapping provider");
                }
                var editor = new SmokeEditor(store)
                {
                    IsLocal = false,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Position = new(-7100, -7100),
                };
                editor.Show();
                try
                {
                    var point = editor.GetShortcut("Point")!;
                    if (!second)
                    {
                        editor.Camera.Zoom = 18;
                        editor.View();
                        editor.SetPreference("editing.angles", true);
                        var shortcuts = editor.Required<ShortcutsPlugin>();
                        Test(
                            shortcuts.store.Save(shortcuts.keybindPath, point, [new(Avalonia.Input.Key.J)])
                                == null,
                            "Save point key"
                        );
                    }
                    else
                        Test(
                            editor.Camera.Zoom == 18
                                && point.Keys == "J"
                                && editor.Preferences.Get("editing.angles", false),
                            "Reopen camera, shortcut and preference"
                        );

                    var click = new Point(200, 200);
                    editor.Doc.Merge([
                        new(Key.N(1), 1, editor.Camera.World(click), []),
                        new(Key.N(2), 1, editor.Camera.World(click + new Point(3, 0)), []),
                    ]);
                    Test(editor.ActivateTool("editing.point"), "Point tool without default targeting");
                    editor.Click(click);
                    Test(
                        second
                            ? provider.Lookups > 0 && editor.Selected == Key.N(2)
                            : editor.Doc.Items.Count == 3,
                        "Selected snapping implementation controls point placement"
                    );
                    if (editor.Doc.Dirty)
                        editor.Doc.History(false);
                    if (second)
                    {
                        Test(editor.ActivateTool("editing.select"), "Select tool");
                        editor.Click(click);
                        Test(
                            editor.ActiveTool == "editing.select"
                                && editor.Selected == Key.N(1)
                                && editor.PluginFaults.Any(f =>
                                    f.PluginId == "nearby" && f.Contribution.EndsWith("/Inset")
                                ),
                            "A failed area style leaves selection usable"
                        );
                        CheckProviderPicker(editor);
                    }
                }
                finally
                {
                    editor.Close();
                }
            }
            Program.Log("Free placement, replacement snapping and second-launch preferences passed.");
        }
        finally
        {
            Environment.SetEnvironmentVariable("ATLASFORGE_DATA", original);
        }
    }

    static void CheckProviderPicker(SmokeEditor editor)
    {
        var window = editor.SettingsDialog("plugins");
        window.ShowInTaskbar = window.ShowActivated = false;
        window.Show(editor);
        try
        {
            window.UpdateLayout();
            var picker = window
                .GetVisualDescendants()
                .OfType<ComboBox>()
                .Single(c => Avalonia.Automation.AutomationProperties.GetName(c) == "Snapping provider");
            var toggle = window
                .GetVisualDescendants()
                .OfType<CheckBox>()
                .Single(box => Avalonia.Automation.AutomationProperties.GetName(box) == "Nearby point");
            Test(picker.SelectedItem is ComboBoxItem { Content: "Nearby point" }, "Friendly provider name");
            toggle.IsChecked = false;
            Test(picker.SelectedItem is ComboBoxItem { IsEnabled: false }, "Unavailable preference");
            toggle.IsChecked = true;
            Test(picker.SelectedItem is ComboBoxItem { Content: "Nearby point" }, "Restore preference");
            picker.SelectedIndex = 0;
            Test(editor.store.ProviderSelection == "", "Reset provider to Automatic");
        }
        finally
        {
            window.Close();
        }
    }

    sealed class LayoutProbe : IAtlasPlugin
    {
        public bool ShowSidebar { get; set; }

        public void Configure(PluginBuilder p)
        {
            p.Panel("layout.sidebar", _ => ShowSidebar, _ => Ui.Note("Sidebar"));
            p.Dock("layout.first", "First", DockSide.Left, _ => Ui.Note("First"));
            p.Dock("layout.second", "Second", DockSide.Left, _ => Ui.Note("Second"), initiallyVisible: false);
            p.Dock("layout.hidden", "Hidden", DockSide.Bottom, _ => Ui.Note("Hidden"));
            p.Dock(
                "layout.transfer",
                "Transfer",
                DockSide.Right,
                _ => Ui.Note("Transfer"),
                close: e => e.SetDockVisible("layout.transfer", false)
            );
            p.Dock(
                "layout.float",
                "Floating",
                DockSide.Right,
                _ => Ui.Note("Floating"),
                initiallyVisible: false,
                initiallyFloating: true
            );
        }
    }

    static void CheckDockRestart(string folder)
    {
        SmokeEditor Open()
        {
            var store = new PluginStore(folder, defaultsOnly: true, includeBundled: false);
            store.Entries.Add(new PluginEntry("layout", "Layout", () => new LayoutProbe()));
            var window = new SmokeEditor(store, new PluginPreferences(Path.Combine(folder, "layout.json")))
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Position = new(-7100, -7100),
            };
            window.Show();
            window.UpdateLayout();
            return window;
        }

        var first = Open();
        try
        {
            first.SetDockVisible("layout.hidden", false);
            first.SetDockVisible("layout.float", true);
            first.SetDockVisible("layout.second", true);
            first.SetDockVisible("layout.first", true);
            first.UpdateLayout();
            var floating = first.OwnedWindows.Single();
            floating.UpdateLayout();
            var incoming = first
                .GetVisualDescendants()
                .OfType<TabItem>()
                .Single(t =>
                    t.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Transfer")
                );
            first.DragControl(first, incoming, floating.PointToScreen(new(42, 18)));
            floating.UpdateLayout();
            var strip = floating.GetVisualDescendants().OfType<TabControl>().Single();
            Test(
                first.OwnedWindows.Single() == floating
                    && strip.ItemCount == 2
                    && strip.Items[0] == incoming
                    && first.IsDockActive("layout.transfer")
                    && !first.IsDockActive("layout.float"),
                "Join a floating tab before its original panel"
            );
            first.DragControl(floating, incoming, floating.PointToScreen(new(280, 18)));
            floating.UpdateLayout();
            Test(
                strip.Items[1] == incoming && first.OwnedWindows.Count == 1,
                "Reorder within floating window"
            );
            var away = first.PointToScreen(new(first.ClientSize.Width + 120, 160));
            first.DragControl(floating, incoming, away, source =>
                source.RaiseEvent(
                    new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Avalonia.Input.Key.Escape }
                )
            );
            floating.UpdateLayout();
            Test(
                first.OwnedWindows.Single() == floating && strip.Items[1] == incoming,
                "Cancel tear-off from a floating group"
            );
            var grip = floating
                .GetVisualDescendants()
                .OfType<Border>()
                .Single(b => b.Name == "FloatingHeader");
            var moved = new PixelPoint(floating.Position.X + 80, floating.Position.Y + 60);
            var grab = grip.PointToScreen(new(10, 10));
            first.DragControl(floating, grip, new(grab.X + 80, grab.Y + 60));
            Test(
                first.OwnedWindows.Single() == floating && strip.ItemCount == 2 && floating.Position == moved,
                "Move a floating group without tearing off the selected tab"
            );
            var close = floating
                .GetVisualDescendants()
                .OfType<Button>()
                .Single(b => ToolTip.GetTip(b) as string == "Close Transfer");
            close.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Test(first.IsDockActive("layout.float") && strip.ItemCount == 1, "Hide one floating tab");
            first.SetDockVisible("layout.transfer", true);
            Test(
                strip.Items[1] == incoming && first.IsDockActive("layout.transfer"),
                "Reopen floating tab in its group"
            );
            var group = first.GetVisualDescendants().OfType<TabControl>().Single(t => t.IsVisible);
            group.SelectedIndex = 1;
        }
        finally
        {
            first.Close();
        }
        var restored = Open();
        try
        {
            var group = restored.GetVisualDescendants().OfType<TabControl>().Single(t => t.IsVisible);
            Test(
                group.ItemCount == 2
                    && restored.IsDockActive("layout.second")
                    && !restored.IsDockActive("layout.hidden")
                    && restored.IsDockActive("layout.transfer")
                    && !restored.IsDockActive("layout.float")
                    && restored.OwnedWindows.Count == 1,
                $"Restore hidden, grouped, active and floating panels after restart ({group.ItemCount}, {group.SelectedIndex}, {restored.OwnedWindows.Count}, {restored.OwnedWindows.FirstOrDefault()?.Title})"
            );
            var floating = restored.OwnedWindows.Single();
            floating.UpdateLayout();
            var strip = floating.GetVisualDescendants().OfType<TabControl>().Single();
            Test(strip.ItemCount == 2 && strip.SelectedIndex == 1, "Restore floating order and active tab");
            var incoming = (TabItem)strip.SelectedItem!;
            restored.DragControl(
                floating,
                incoming,
                restored.PointToScreen(new(restored.ClientSize.Width + 120, 150))
            );
            Test(
                restored.OwnedWindows.Count == 2
                    && restored.IsDockActive("layout.float")
                    && restored.IsDockActive("layout.transfer"),
                "Tear a tab into a separate floating window"
            );
            var other = restored.OwnedWindows.Single(w => w != floating);
            other.UpdateLayout();
            restored.DragControl(other, incoming, floating.PointToScreen(new(180, 100)));
            Test(
                restored.OwnedWindows.Single() == floating && strip.ItemCount == 2,
                "Join two floating windows"
            );
            restored.MoveDock("layout.transfer", DockSide.Right);
            Test(
                restored.IsDockActive("layout.float") && strip.ItemCount == 1,
                "Dock one member of a floating group"
            );
            var probe = restored.Required<LayoutProbe>();
            probe.ShowSidebar = true;
            restored.RefreshPanels();
            restored.UpdateLayout();
            var inspector = restored
                .GetVisualDescendants()
                .OfType<TabItem>()
                .Single(t =>
                    t.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Inspector")
                );
            restored.DragControl(restored, inspector, floating.PointToScreen(new(150, 100)));
            Test(
                restored.IsDockActive("atlas.inspector") && strip.ItemCount == 2,
                "Group the contextual inspector"
            );
            probe.ShowSidebar = false;
            restored.RefreshPanels();
            Test(
                strip.ItemCount == 1 && restored.IsDockActive("layout.float"),
                "Hiding contextual content selects the remaining floating tab"
            );
            probe.ShowSidebar = true;
            restored.RefreshPanels();
            Test(
                restored.IsDockActive("layout.float") && strip.ItemCount == 2,
                $"Showing contextual content preserves the selected floating tab ({strip.ItemCount}, {strip.SelectedIndex}, {floating.Title})"
            );
            Program.Log("Dock session restored from disk in a new editor.");
        }
        finally
        {
            restored.Close();
        }
    }

    async Task ExerciseIndividualPlugins(Func<PluginStore> isolatedStore)
    {
        foreach (var id in isolatedStore().Entries.Select(entry => entry.Id))
        {
            var isolated = isolatedStore();
            var required = isolated
                .Entries.Single(e => e.Id == id)
                .Manifest.Dependencies.Where(d => !d.Optional)
                .Select(d => d.Id)
                .ToHashSet();
            foreach (var entry in isolated.Entries)
                entry.Enabled =
                    entry.Id == id
                    || required.Contains(entry.Id)
                    || (id == "validation" && entry.Id == "validation.panel");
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
                    await CheckIsolatedValidation(window, node);
                if (id == "changes")
                    CheckIsolatedChanges(window, node);
                if (id == "files")
                    await window.CheckManualDownload(node);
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
                // An assertion can fail before Replace clears the test node. Never leave
                // an offscreen editor waiting for confirmation to discard synthetic edits.
                window.closing = true;
                window.Close();
            }
        }
        Program.Log("Each bundled plugin opened independently, handled document changes and closed.");
    }

    async Task CheckManualDownload(Feature edit)
    {
        Test(Run("files.download") && CurrentTool is DownloadArea, "Select download without Live");
        var tool = (DownloadArea)CurrentTool!;
        var downloaded = new Feature(Key.N(47), 1, Camera.Center, []);
        tool.Fetch = (box, _) =>
        {
            Test(box.Contains(Camera.Center), "Download rectangle spans map center");
            return Task.FromResult(new List<Feature> { downloaded });
        };
        var center = Camera.Screen(Camera.Center);
        Click(center);
        Test(CurrentTool == tool && Doc.Find(downloaded.Key) == null, "Ignore empty rectangle");
        Click(center + new Point(20, 20), drag: center - new Point(20, 20));
        Test(
            Doc.Find(downloaded.Key) != null && Doc.Find(edit.Key) != null && Doc.Dirty,
            "Merge area without losing edits"
        );
        var cancel = RunAsync("files.clear");
        OwnedWindows.Single(w => w.Title == "Discard unsaved edits?").Close(false);
        await cancel;
        Test(Doc.Dirty && Doc.Find(edit.Key) != null, "Cancel clear retains edits");
        var clear = RunAsync("files.clear");
        OwnedWindows.Single(w => w.Title == "Discard unsaved edits?").Close(true);
        await clear;
        Test(!Unsaved && Doc.Items.Count == 0 && Selected == null, "Confirmed clear resets the map");
    }

    static async Task CheckIsolatedValidation(SmokeEditor window, Feature node)
    {
        window.Run("validation.toggle");
        window.UpdateLayout();
        var review = window.GetVisualDescendants().OfType<TabControl>().Single(t => t.IsVisible);
        if (review.TranslatePoint(default, window.Surface)?.X >= 0 || window.SidePanel != null)
            throw new Exception("Validation did not open left of the map");
        var stack = (Grid)review.Parent!;
        var column = ((Grid)stack.Parent!).ColumnDefinitions[Grid.GetColumn(stack)];
        var initialWidth = column.Width;
        column.Width = new(150);
        window.UpdateLayout();
        if (review.Bounds.Width != 280)
            throw new Exception("Left dock did not stop at its minimum width");
        column.Width = initialWidth;
        window.UpdateLayout();
        var group = review.GetVisualDescendants().OfType<ValidationPanel.CategoryView>().Single();
        var rows = group.Rows;
        window.CheckDockDrag(review);
        if (!rows.IsVisible || rows.ItemCount != 1)
            throw new Exception("New untagged point was not reported");
        group.Toggle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        window.Doc.Merge([
            new Feature(Key.N(42), 1, node.Position + new Point(10, 0), []),
            new Feature(Key.N(43), 1, node.Position + new Point(20, 0), [], new() { ["fixme"] = "survey" }),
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
        Program.Log("Validation grouping, collapse, scan, selection, correction and scrolling passed.");
    }

    static void CheckIsolatedChanges(SmokeEditor window, Feature node)
    {
        const string id = "changes.panel";
        Test(!window.IsDockActive(id), "Changes starts hidden");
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
        var review = window.GetVisualDescendants().OfType<TabControl>().Single(t => t.IsVisible);
        var list = review.GetVisualDescendants().OfType<ListBox>().Single();
        Test(
            window.IsDockActive(id)
                && review.TranslatePoint(default, window.Surface)?.X >= window.MapViewport.Right,
            "Changes opens on its registered right edge"
        );
        var layer = window.GetVisualDescendants().OfType<ChangeOverlay>().Single();
        var cafe = list.GetVisualDescendants()
            .OfType<Button>()
            .Single(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "+ name=Cafe"));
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
            + new Point(camera.Size.Width / 2 - layer.Bounds.Width * 0.4, layer.Bounds.Height * 0.1)
                / camera.Scale;
        camera.Center = center;
        window.View();
        cafe.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (window.Selected != selected || camera.Center != center || camera.Zoom != 18)
            throw new Exception("Selecting a central change moved the camera or missed the feature");
        CheckChangeGroups(window, node.Key, selected, list);
        window.MarkSaved(window.Doc.UnsavedChanges.ToArray(), "Saved");
        if (list.ItemCount != 0)
            throw new Exception("Saved items remained in the panel");
        open.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (layer.IsVisible || window.IsDockActive(id))
            throw new Exception("Changes panel did not close");
        Test(window.MoveDock(id, DockSide.Bottom), "Move plugin panel to bottom");
        window.SetDockVisible(id, false);
        open.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();
        Test(
            window.IsDockActive(id)
                && list.TranslatePoint(default, window.Surface)?.Y >= window.MapViewport.Bottom,
            "Reopening uses the user placement and keeps the plugin control"
        );
        window.ResetDocks();
        window.UpdateLayout();
        Test(
            window.IsDockActive(id)
                && list.TranslatePoint(default, window.Surface)?.X >= window.MapViewport.Right,
            "Reset restores the plugin's registered edge"
        );
        window.SetDockVisible(id, false);
        Program.Log("Plugin dock default, placement override, reopen and reset passed.");
        Program.Log("Changes panel, tag preview, map focus, overlay toggle and save passed.");
    }

    static void CheckChangeGroups(SmokeEditor window, Key first, Key selected, ListBox list)
    {
        var center = window.Camera.Center;
        var way = window.Doc.Way([first.Id, selected.Id], false);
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
        if (list.ItemCount != 3 || window.Selected != way.Key || window.Camera.Center != center)
            throw new Exception("Expanding a way should reveal its two nodes without navigating");
        list.GetVisualDescendants()
            .OfType<Button>()
            .Single(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "+ name=Cafe"))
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
        Program.Log("Grouped way expansion, node selection, refresh, collapse, revert and undo passed.");
    }

    static void CheckFailedSource(PluginStore fallback)
    {
        foreach (var entry in fallback.Entries)
            entry.Enabled = entry.Id == "live";
        var broken = new PluginEntry("probe.failed", "Failed source", () => new FailedSource());
        fallback.Entries.Add(broken);
        var recovered = new SmokeEditor(fallback);
        try
        {
            if (
                broken.State != PluginState.Failed
                || recovered.HasValidationRules
                || recovered.DataSourceId != "live"
                || recovered.Map.BuildMesh(default, []).Lines.Length != 0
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
    }

    static async Task ExerciseDisabledShell(PluginStore configuration)
    {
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
            CheckToolLifecycle(shell, probe);
            CheckFloatingDefaults(shell);
            await ExerciseAnalysis(shell, probe);
            shell.sections.SelectedIndex = 0;
            await CheckDependencies(shell, dependency, consumer);
            await CheckRestartPrompt(shell, configuration);
            Program.Log("Base window and plugin settings passed with all plugins disabled.");
        }
        finally
        {
            shell.Close();
            if (probe.Initialized)
                throw new Exception("Plugin shutdown did not complete.");
        }
    }

    static void CheckFloatingDefaults(SmokeEditor shell)
    {
        const string id = "probe.results";
        void CheckBounds()
        {
            var window = shell.OwnedWindows.Single();
            window.UpdateLayout();
            Test(
                shell.IsDockActive(id)
                    && window.Position == shell.PointToScreen(new Point(80, 64))
                    && window.ClientSize == new Size(420, 360),
                "Plugin floating size and position"
            );
        }
        CheckBounds();
        var moved = shell.PointToScreen(new Point(120, 100));
        shell.OwnedWindows.Single().Position = moved;
        shell.SetDockVisible(id, false);
        shell.SetDockVisible(id, true);
        Test(shell.OwnedWindows.Single().Position == moved, "Saved floating position takes precedence");
        shell.MoveDock(id, DockSide.Right);
        shell.SetDockVisible(id, false);
        shell.SetDockVisible(id, true);
        Test(shell.IsDockActive(id) && !shell.OwnedWindows.Any(), "Saved dock overrides floating default");
        shell.ResetDocks();
        CheckBounds();
        shell.SetDockVisible(id, false);
        shell.ResetDocks();
        Test(!shell.OwnedWindows.Any(), "Reset keeps a hidden floating panel hidden");
        shell.SetDockVisible(id, true);
        CheckBounds();
        shell.CheckStackedDocks();
        shell.ResetDocks();
        shell.SetDockVisible(id, false);
        Program.Log("Plugin floating defaults, saved placement and reset passed.");
    }

    static void CheckToolLifecycle(SmokeEditor shell, ToolProbe probe)
    {
        if (
            shell.Commands.Any()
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
    }

    static async Task ExerciseAnalysis(SmokeEditor shell, ToolProbe probe)
    {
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
        var checks = shell.CaptureValidationRules();
        if (checks.Single()(shell.Doc).Check(shell.Doc.Items[key]).Single().Category != "Probe names")
            throw new Exception("Custom validation rule did not run independently");
        shell.Layers.Single().Visible = false;
        if (probe.Resets != 1)
            throw new Exception("Layer hide did not reset");
        await CheckTemporaryCommands(shell, probe);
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
        if (shell.CaptureValidationRules().Single()(shell.Doc).Check(shell.Doc.Items[key]).Any())
            throw new Exception("Custom validation did not follow edits");
        Program.Log("Custom rule without bundled validation passed.");
        await CheckDocumentReplacement(shell, probe, key);
        using var cancel = new CancellationTokenSource();
        var document = shell.Doc;
        var nodes = Enumerable
            .Range(0, UiMetrics.MergeBatchSize + 1)
            .Select(i => new Feature(Key.N(1000 + i), 1, new Point(50 + i, 50), []))
            .ToList();
        void Stop(DocumentChange change) => cancel.Cancel();
        document.Changed += Stop;
        try
        {
            await shell.MergeAsync(nodes, cancel.Token);
            throw new Exception("Merge ignored cancellation.");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        finally
        {
            document.Changed -= Stop;
        }
        if (document.Items.Count != UiMetrics.MergeBatchSize || document.Index.Dirty.Any())
            throw new Exception("Cancellation left accepted cells unpublished.");
        Program.Log("Cancellation published accepted download batches.");
    }

    static async Task CheckTemporaryCommands(SmokeEditor shell, ToolProbe probe)
    {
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
    }

    static async Task CheckDocumentReplacement(SmokeEditor shell, ToolProbe probe, Key key)
    {
        var count = 0;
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
    }

    static async Task CheckDependencies(SmokeEditor shell, PluginEntry dependency, PluginEntry consumer)
    {
        var window = shell.SettingsDialog();
        window.ShowInTaskbar = window.ShowActivated = false;
        var closed = window.ShowDialog(shell);
        window.UpdateLayout();
        CheckBox Toggle(string name) =>
            window
                .GetVisualDescendants()
                .OfType<CheckBox>()
                .Single(box => Avalonia.Automation.AutomationProperties.GetName(box) == name);
        Toggle(consumer.Name).IsChecked = true;
        window.UpdateLayout();
        var enable = SettingsAction(window, "Enable all");
        var approvals = window
            .GetVisualDescendants()
            .OfType<CheckBox>()
            .Where(box => box.Content is string text && text.StartsWith("I trust ", StringComparison.Ordinal))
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
        SettingsAction(window, "Disable all")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (consumer.Enabled || dependency.Enabled)
            throw new Exception("Failed to disable dependents");
        SettingsAction(window, "Done")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await closed;
        if (shell.OwnedWindows.Any())
            throw new Exception("Unnecessary restart after reverting dependencies");
        PluginHost.Log("Dependency approvals and dependent disable review passed.");
    }

    static async Task CheckRestartPrompt(SmokeEditor shell, PluginStore configuration)
    {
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
                        .Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == entry.Name);
                    box.IsChecked = !box.IsChecked;
                    if (revert)
                        box.IsChecked = !box.IsChecked;
                }
            }
            if (window.OwnedWindows.Any())
                throw new Exception("Restart prompt appeared before Done");
            SettingsAction(window, "Done")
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
        if (shell.Commands.Any() || toggled.Any(e => !e.Enabled))
            throw new Exception("Deferring restart lost settings or changed the active plugins");
        await ClickDone(false);
        if (shell.OwnedWindows.Any())
            throw new Exception("Unexpected repeat restart prompt");
        Program.Log("Plugin restart on Done, multiple changes, Later and revert passed.");
    }
}
