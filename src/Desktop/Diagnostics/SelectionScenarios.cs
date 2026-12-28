using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace AtlasForge;

partial class SmokeEditor
{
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
        outerRole.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Avalonia.Input.Key.Enter });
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

    void ExerciseSelection(long squaredState, IReadOnlyList<Key> squaredSelection)
    {
        var cameraBeforeBox = Camera.Center;
        Click(new(570, 520), drag: new(430, 380));
        Test(
            Selection.SequenceEqual(squaredSelection) && Camera.Center == cameraBeforeBox,
            "Left drag replaces selection without panning"
        );
        CheckSelectionDrag(new(500, 450), cameraBeforeBox, squaredState);
        Click(new(180, 330), drag: new(470, 370), mods: KeyModifiers.Shift);
        Test(Selection.Count == 2 && Selection.Contains(squaredSelection[0]), "Shift drag adds enclosed way");
        CheckSelectionDrag(new(250, 350), cameraBeforeBox, squaredState);
        Click(new(250, 350));
        CheckSelectionDrag(new(250, 350), cameraBeforeBox, squaredState);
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
        CheckToolPanning(cameraBeforeBox, squaredState);
    }

    void CheckSelectionDrag(Point start, Point cameraBeforeBox, long squaredState)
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
                    (Camera.Screen(Doc.Items[Key.N(pair.Key)].Position) - Camera.Screen(pair.Value) - delta)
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

    void CheckToolPanning(Point cameraBeforeBox, long squaredState)
    {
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
    }

    void ExerciseNavigation()
    {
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
    }
}
