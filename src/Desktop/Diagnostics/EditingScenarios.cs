using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace AtlasForge;

partial class SmokeEditor
{
    void ExerciseDraftHistory()
    {
        Replace(new Document(), "UI checks", false);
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
        Test(IsDockActive("changes.panel"), "Open Changes");
        Run("validation.toggle");
        UpdateLayout();
        Test(
            IsDockActive("changes.panel") && Map.Bounds.Width < Bounds.Width,
            "Validation leaves Changes open"
        );
        Run("validation.toggle");
        UpdateLayout();
        changesButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Test(!IsDockActive("changes.panel"), "Close Changes");
    }

    async Task CheckAutoOpen(string geometry)
    {
        var presets = Required<PresetsPlugin>();
        for (int attempt = 0; attempt < 100 && presets.Picker?.IsOpen != true; attempt++)
            await Task.Delay(20);
        var picker = presets.Picker ?? throw new Exception($"Missing {geometry} preset dropdown");
        Test(
            picker.IsOpen && picker.Target == presets.PickerAnchor && picker.Target != null,
            $"Anchor {geometry} presets in the inspector"
        );
        picker.Hide();
        Test(!HasPendingEdits, $"Dismiss {geometry} presets without editing");
    }

    async Task ExerciseInspector()
    {
        var presets = Required<PresetsPlugin>();
        presets.UseCatalog(await presets.initialCatalog);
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
        await ExerciseValidationDock(canvas);
        await ExerciseAreaTags(canvas);
    }

    async Task ExerciseValidationDock(Rect canvas)
    {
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
        var validationTab = validationGroup.FindAncestorOfType<TabControl>()!;
        var inspectorTab = sidebar.FindAncestorOfType<TabControl>()!;
        DragControl(
            this,
            (TabItem)validationTab.SelectedItem!,
            inspectorTab.PointToScreen(new(90, inspectorTab.Bounds.Height - 50))
        );
        Test(
            IsDockActive("validation.panel")
                && IsDockActive("atlas.inspector")
                && validationGroup.TranslatePoint(default, this)?.Y
                    > sidebar.TranslatePoint(default, this)?.Y,
            "Stack Validation below Inspector on the right"
        );
        using (var stacked = new RenderTargetBitmap(new((int)ClientSize.Width, (int)ClientSize.Height)))
        {
            stacked.Render(this);
            stacked.Save("stacked.png");
        }
        WithTip("Review unsaved map changes")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        UpdateLayout();
        var changes = (TabItem)inspectorTab.SelectedItem!;
        var lower = validationGroup.FindAncestorOfType<TabControl>()!;
        DragControl(this, changes, lower.PointToScreen(new(100, lower.Bounds.Height * .4)));
        var middle = changes.FindAncestorOfType<TabControl>()!;
        Test(
            IsDockActive("atlas.inspector")
                && IsDockActive("changes.panel")
                && IsDockActive("validation.panel")
                && inspectorTab.Bounds.Bottom <= middle.Bounds.Top
                && middle.Bounds.Bottom <= lower.Bounds.Top,
            "Third right panel inserts above the lower section"
        );
        MoveDock("changes.panel", DockSide.Left);
        UpdateLayout();
        var divider = ((Grid)inspectorTab.Parent!).Children.OfType<GridSplitter>().Single();
        DragControl(this, changes, divider.PointToScreen(new(100, divider.Bounds.Height / 2)));
        middle = changes.FindAncestorOfType<TabControl>()!;
        Test(
            IsDockActive("changes.panel")
                && inspectorTab.Bounds.Bottom <= middle.Bounds.Top
                && middle.Bounds.Bottom <= lower.Bounds.Top,
            "Drop directly on the divider between two panels"
        );
        DragControl(this, changes, inspectorTab.PointToScreen(new(100, 18)));
        Test(
            inspectorTab.ItemCount == 2
                && inspectorTab.SelectedItem == changes
                && IsDockActive("changes.panel")
                && IsDockActive("validation.panel")
                && !IsDockActive("atlas.inspector")
                && ((Grid)inspectorTab.Parent!).Children.OfType<GridSplitter>().Count() == 1,
            "Return the middle panel to the upper tab group without disturbing the lower panel"
        );
        DragControl(this, changes, lower.PointToScreen(new(100, 18)));
        var saved = DockLayout.Read(Preferences);
        Test(
            lower.ItemCount == 2
                && lower.SelectedItem == changes
                && IsDockActive("atlas.inspector")
                && !IsDockActive("validation.panel")
                && IsDockActive("changes.panel")
                && saved.RowFor("changes.panel", DockSide.Right)
                    == saved.RowFor("validation.panel", DockSide.Right)
                && saved.RowFor("changes.panel", DockSide.Right)
                    != saved.RowFor("atlas.inspector", DockSide.Right),
            "Save the selected tab with the lower group"
        );
        WithTip("Close Changes").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        UpdateLayout();
        Test(
            IsDockActive("atlas.inspector")
                && IsDockActive("validation.panel")
                && !IsDockActive("changes.panel"),
            "Close the grouped tab and restore Validation"
        );
        Program.Log("Third panel inserted between right-side groups, regrouped by header and closed.");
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
        WithTip("Close Validation").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        UpdateLayout();
        Test(
            !IsDockActive("validation.panel")
                && Map.Bounds == canvas
                && Required<TagsPlugin>().tagForm!.Inputs["name"] == name,
            "Closing validation preserves the inspector"
        );
        ResetDocks();
        UpdateLayout();
        Program.Log("Left validation dock, right stack, map centering and simultaneous tag editing passed.");
        await ExerciseTagEditing(name);
    }

    async Task ExerciseTagEditing(TextBox name)
    {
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
        await CheckPinDrag();
    }

    async Task CheckPinDrag()
    {
        var node = Doc.Items.Values.Single();
        var zoom = Camera.Zoom;
        Camera.Zoom = 19;
        Camera.Center = node.Position;
        View(false);
        Commit([node with { Tags = new Dictionary<string, string> { ["amenity"] = "bench" } }], node.Key);
        Select(null);
        var grab = Camera.Screen(node.Position) - new Point(0, 15);
        using var bitmap = new RenderTargetBitmap(new((int)Camera.Size.Width, (int)Camera.Size.Height));
        for (int i = 0; i < 60 && PickOverlay(grab) != node.Key; i++)
        {
            await Task.Delay(25);
            bitmap.Render(Surface);
        }
        Test(PickOverlay(grab) == node.Key, "Bench icon is pickable above its node");
        var delta = new Point(52, 32);
        Click(grab, drag: grab + delta);
        var moved = Doc.Find(node.Key)!.Position;
        Test(Selected == node.Key && (Camera.Screen(moved) - Camera.Screen(node.Position) - delta).ToVector().Length < 0.01, "Dragging the bubble preserves the grab offset");
        Run("Undo");
        Test(Doc.Find(node.Key)!.Position == node.Position, "Undo bubble drag");
        Run("Undo");
        Camera.Zoom = zoom;
        View(false);
        Program.Log("Node bubble drag, grab offset and undo passed.");
    }

    async Task ExerciseAreaTags(Rect canvas)
    {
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
        Test(
            Selected == null && !sidebar.IsVisible && !IsDockActive("atlas.inspector"),
            "Deselect inside area"
        );
    }

    async Task ExerciseMapLabels()
    {
        HoverAt(new(300, 440));
        Test(Hover == null, "Clear area center ignores hover");
        HoverAt(new(300, 418));
        Test(Hover?.IsArea == true, "Hover inside area band");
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
    }

    async Task ExerciseSnapping()
    {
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
        Test(Required<PresetsPlugin>().Picker == null, "Inserting a vertex leaves presets closed");
        Program.Log("Preset dropdown opened for new points, ways and areas only.");
        Test(Doc.Items.Values.Any(f => f.Nodes.Length == 3), "Insert vertex");
        Run("Undo");
        Test(Doc.Items.Values.Any(f => f.Nodes.Length == 2), "Undo insertion");
        Run("Redo");
        Test(Doc.Items.Values.Any(f => f.Nodes.Length == 3), "Redo insertion");
        CheckDiffHandles();
    }

    void ExerciseSplitAndCombine()
    {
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
        CheckCombineConflict();
        PressMapKey(Avalonia.Input.Key.Apps);
        var combine = featureMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "Combine"));
        var rows = featureMenu.Items.OfType<MenuItem>().ToList();
        var copy = rows.Single(item => Equals(item.Tag, "Copy"));
        var transform = rows.Single(item => Equals(item.Header, "Transform"));
        var firstTransform = transform.Items.OfType<MenuItem>().First();
        featureMenu.UpdateLayout();
        var arrow = transform
            .GetVisualDescendants()
            .OfType<Control>()
            .Single(c => c.Name == "PART_ChevronPath");
        double RightEdge(Control control) =>
            control.TranslatePoint(new Point(control.Bounds.Width, 0), featureMenu)!.Value.X;
        foreach (var row in rows.Where(row => row.Header is Grid))
        {
            var shortcut = ((Grid)row.Header!).Children.OfType<TextBlock>().Last();
            if (!string.IsNullOrEmpty(shortcut.Text))
                Test(
                    Math.Abs(RightEdge(shortcut) - RightEdge(arrow)) < 1,
                    $"Align {row.Tag} shortcut with submenu arrow"
                );
        }
        Test(
            copy.Icon != null
                && combine.Icon != null
                && rows.IndexOf(copy) < rows.IndexOf(combine)
                && rows.IndexOf(combine) < rows.IndexOf(transform)
                && Equals(firstTransform.Tag, "Move")
                && firstTransform.Icon != null
                && transform.Items.OfType<MenuItem>().Any(item => Equals(item.Tag, "Rotate"))
                && Equals(rows.Last().Tag, "Delete"),
            "Common feature actions have icons and precede grouped transforms and deletion"
        );

        combine.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Program.Log("Feature menu, shortcut labels and combined selection passed.");
        Test(Selection.Count == 1 && Doc.Items[Selection[0]].Nodes.Length == 3, "Combine lines");
        PressMapKey(Avalonia.Input.Key.A);
        Click(new(450, 350));
        PressMapKey(Avalonia.Input.Key.Enter);
        Test(Doc.Items[Selection[0]].Nodes.Length == 4, "Continue a line");
    }

    void CheckCombineConflict()
    {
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
    }

    (long State, IReadOnlyList<Key> Selection) ExerciseSquaring()
    {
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
        return (squaredState, squaredSelection);
    }
}
