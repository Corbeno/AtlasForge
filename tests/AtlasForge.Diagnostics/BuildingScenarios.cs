using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace AtlasForge;

partial class SmokeEditor
{
    async Task ExerciseBuildingTools()
    {
        var selector = WithTip("Choose mode");
        var modesMenu = (Flyout)selector.Flyout!;
        modesMenu.ShowAt(selector);
        await Task.Delay(100);
        CaptureMenu(modesMenu, "modes.png");
        void Click(Button button) =>
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        void Toggle(string tip)
        {
            Click(
                ((Control)modesMenu.Content!)
                    .GetVisualDescendants()
                    .OfType<Button>()
                    .Single(b => ToolTip.GetTip(b) as string == tip)
            );
            UpdateLayout();
            Test(modesMenu.IsOpen, "Keep mode menu open when changing favorites");
        }
        Toggle("Add Standard to favorites");
        Toggle("Add Buildings to favorites");
        Test(
            Preferences.Get("editor.favoriteModes", Array.Empty<string?>()).Contains(null),
            "Save Standard favorite"
        );
        CaptureMenu(modesMenu, "modes-starred.png");
        modesMenu.Hide();
        Click(WithTip("Buildings"));
        UpdateLayout();
        Test(ActiveMode?.Id == "buildings.trace", "Switch away from starred Standard");
        CaptureToolbar(
            WithTip("Choose mode").GetVisualAncestors().OfType<WrapPanel>().First(),
            "quick-switch.png"
        );
        Click(WithTip("Standard"));
        Test(ActiveMode == null, "Return to Standard from favorite");
        UpdateLayout();
        selector = WithTip("Choose mode");
        modesMenu = (Flyout)selector.Flyout!;
        modesMenu.ShowAt(selector);
        await Task.Delay(100);
        Toggle("Remove Standard from favorites");
        Test(
            Preferences
                .Get("editor.favoriteModes", Array.Empty<string?>())
                .SequenceEqual(["buildings.trace"]),
            "Remove only Standard favorite"
        );
        modesMenu.Hide();
        Click(WithTip("Buildings"));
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
        CaptureToolbar(buildingBar, "building-bar.png");
        var fullWidth = buildingBar.MaxWidth;
        buildingBar.MaxWidth = 580;
        CaptureToolbar(buildingBar, "building-bar-compact.png");
        Test(
            buildingBar.Bounds.Height is > 50 and < 90 && buildingBar.Bounds.Width <= 580,
            "Building controls wrap on narrow maps"
        );
        buildingBar.MaxWidth = fullWidth;
        UpdateLayout();
        await ExerciseBuildingPresets(picker);
        Run("buildings.square");
        Test(
            squareToggle.IsChecked == false && !Preferences.Get("buildings.autoSquare", true),
            "Toggle auto-square"
        );
        Run("buildings.square");
    }

    async Task ExerciseBuildingPresets(Button picker)
    {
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
    }

    void ExerciseBuildingShortcuts()
    {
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
    }

    void ExerciseRectangles()
    {
        Click(new(200, 200));
        Click(new(300, 200));
        Click(new(300, 300));
        var firstBuilding = Doc.Items.Values.Single(f => f.Closed);
        Test(firstBuilding.Get("building") == "house" && Selected == null, "Building tags and selection");
        CheckRectangleSnapping(firstBuilding);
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
    }

    void CheckRectangleSnapping(Feature firstBuilding)
    {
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
    }

    void ExerciseSquaredAreas()
    {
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
    }
}
