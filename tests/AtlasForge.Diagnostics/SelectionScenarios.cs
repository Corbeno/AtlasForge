using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace AtlasForge;

partial class SmokeEditor
{
    Overlay SelectionLayer()
    {
        var draw = plugins
            .Resolve(p => p.Overlays)
            .Single(layer => layer.Id == "editing.selection")
            .Item.Draw;
        var layer = new Overlay { Draw = dc => draw(this, dc) };
        layer.Measure(Camera.Size);
        layer.Arrange(new Rect(Camera.Size));
        return layer;
    }

    unsafe void CheckCourtyardHighlights(bool selected, bool hovered)
    {
        using var image = new RenderTargetBitmap(new(600, 550));
        image.Render(SelectionLayer());
        var pixels = new uint[120 * 20];
        fixed (uint* ptr = pixels)
            image.CopyPixels(new PixelRect(440, 440, 120, 20), (IntPtr)ptr, pixels.Length * 4, 120 * 4);
        uint Alpha(int x) => pixels[2 * 120 + x - 440] >> 24;
        Test((Alpha(458) > 0) == hovered, "Outer glow faces into the building");
        Test(
            (Alpha(472) > 0 && Alpha(528) > 0) == hovered && Alpha(500) == 0,
            "Inner glow follows the courtyard"
        );
        Test(Alpha(480) == 0 && Alpha(520) == 0, "Leave the courtyard stroke visible");
        bool HasDash(int x) =>
            Enumerable
                .Range(0, 20)
                .Any(y =>
                    Math.Abs(y - 10) > 4
                    && Enumerable.Range(x, 10).Any(column => (pixels[y * 120 + column - 440] >> 24) == 255)
                );
        Test(HasDash(482) == selected && HasDash(508) == selected, "Offset selection inside the courtyard");
    }

    void CheckPointHighlights()
    {
        var original = Camera.Zoom;
        Camera.Zoom = 19;
        CheckPointHighlights(false);
        Camera.Zoom = 16;
        CheckPointHighlights(true);
        Camera.Zoom = original;
    }

    unsafe void CheckPointHighlights(bool reduced)
    {
        var point = Doc.Node(Camera.World(new(400, 300))) with
        {
            Tags = new Dictionary<string, string> { ["amenity"] = "bench" },
        };
        var vertex = Doc.Node(Camera.World(new(400, 400)));
        var end = Doc.Node(Camera.World(new(550, 400)));
        var way = Doc.Way([vertex.Key.Id, end.Key.Id], false);
        var group = Enumerable
            .Range(0, 200)
            .Select(i => Doc.Node(Camera.World(new(150 + i % 10 * 10, 150 + i / 10 * 10))))
            .ToArray();
        Commit([point, vertex, end, way, .. group], point.Key);
        var layer = SelectionLayer();
        using var image = new RenderTargetBitmap(new(600, 500));
        var pixels = new uint[40 * 40];
        foreach (var node in new[] { point, vertex })
        foreach (var selected in new[] { false, true })
        {
            Select(selected ? node.Key : null);
            foreach (var hovered in new[] { false, true })
            {
                Hover = hovered ? Doc.Index.Shapes[node.Key] : null;
                image.Render(layer);
                fixed (uint* ptr = pixels)
                    image.CopyPixels(
                        new PixelRect(380, node == point ? 280 : 380, 40, 40),
                        (IntPtr)ptr,
                        pixels.Length * 4,
                        40 * 4
                    );
                uint Alpha(int x) => pixels[20 * 40 + 20 + x] >> 24;
                Test((Alpha(8) > 0) == hovered, "Point glow follows hover independently of selection");
                Test(
                    (Alpha(0) > 0) == ((node == vertex || reduced) && (hovered || selected)),
                    "Keep the map symbol or show a hidden vertex"
                );
                Test(
                    pixels.Take(12 * 40).Any(p => (p >> 24) == 255) == selected,
                    "Point selection ring stays visible"
                );
                if (hovered && !selected)
                    Test(Alpha(8) > Alpha(12) && Alpha(16) == 0, "Point glow fades outward");
            }
        }
        Select(way.Key);
        Hover = Doc.Index.Shapes[vertex.Key];
        image.Render(layer);
        uint pixel = 0;
        image.CopyPixels(new PixelRect(407, 400, 1, 1), (IntPtr)(&pixel), 4, 4);
        Test(pixel != 0, "Hovering a selected way's vertex still shows the point glow");
        Hover = null;
        SelectMany([point.Key, vertex.Key, .. group.Select(n => n.Key)]);
        image.Render(layer);
        image.CopyPixels(new PixelRect(400, 400, 1, 1), (IntPtr)(&pixel), 4, 4);
        Test(pixel != 0, "Bulk selection shows a hidden vertex handle");
        fixed (uint* ptr = pixels)
            image.CopyPixels(new PixelRect(380, 280, 40, 40), (IntPtr)ptr, pixels.Length * 4, 40 * 4);
        Test(
            (pixels[20 * 40 + 20] != 0) == reduced && pixels.Any(p => p != 0),
            "Bulk ring supplies a handle only at reduced detail"
        );
        Run("Undo");
        Program.Log("Point and vertex highlight states passed.");
    }

    unsafe void CheckWayHighlights()
    {
        var layer = SelectionLayer();
        using var image = new RenderTargetBitmap(new(600, 550));
        var originalZoom = Camera.Zoom;
        foreach (
            var (kind, zoom) in new[]
            {
                ("primary", originalZoom),
                ("route", originalZoom),
                ("cycleway", originalZoom),
                ("sidewalk", originalZoom),
                ("building", 19d),
                ("building", 23d),
            }
        )
        {
            Camera.Zoom = zoom;
            var area = kind == "building";
            Point[] corners = area
                ? [new(400, 380), new(550, 380), new(550, 510), new(400, 510)]
                : [new(400, 380), new(550, 380)];
            var nodes = corners.Select(p => Doc.Node(Camera.World(p))).ToArray();
            var ids = nodes.Select(n => n.Key.Id).ToList();
            if (area)
                ids.Add(ids[0]);
            var way = Doc.Way([.. ids], area) with
            {
                Tags = kind switch
                {
                    "building" => new Dictionary<string, string> { ["building"] = "yes" },
                    "route" => new Dictionary<string, string> { ["highway"] = "primary" },
                    "sidewalk" => new Dictionary<string, string>
                    {
                        ["highway"] = "footway",
                        ["footway"] = "sidewalk",
                    },
                    _ => new Dictionary<string, string> { ["highway"] = kind },
                },
            };
            var target = way;
            if (kind == "route")
            {
                target = new Feature(
                    new(Kind.Relation, -810000003),
                    0,
                    default,
                    [],
                    new() { ["type"] = "route", ["route"] = "road" },
                    [new(way.Key, "")]
                );
                Commit([.. nodes, way, target], target.Key);
            }
            else
                Commit([.. nodes, way], way.Key);
            var hit = Doc.Index.Shapes[way.Key] with { Data = target };
            foreach (var selected in new[] { false, true })
            {
                Select(selected ? target.Key : null);
                foreach (var hovered in new[] { false, true })
                {
                    Hover = hovered ? hit : null;
                    image.Render(layer);
                    var pixels = new uint[40 * 48];
                    fixed (uint* ptr = pixels)
                        image.CopyPixels(
                            new PixelRect(420, 356, 40, 48),
                            (IntPtr)ptr,
                            pixels.Length * 4,
                            40 * 4
                        );
                    bool Painted(int from, int to) =>
                        pixels.AsSpan((24 + from) * 40, (to - from) * 40).ContainsAnyExcept(0u);
                    int radius =
                        kind is "primary" or "route" ? 5
                        : area ? 1
                        : 2;
                    Test(!Painted(-radius, radius), $"{kind} overlay leaves the stroke and dashes clear");
                    // The dashed border is opaque even over the soft hover glow.
                    Test(
                        pixels.Take(20 * 40).Any(p => (p >> 24) == 255) == selected,
                        $"{kind} offset selection"
                    );
                    Test(Painted(radius + 2, radius + 3) == hovered, $"{kind} hover band");
                    uint Alpha(int y) => pixels[(24 + y) * 40] >> 24;
                    if (hovered && !selected)
                    {
                        var near = Alpha(-radius - 3);
                        var far = Alpha(-radius - (area ? 8 : 7));
                        Test(
                            near > far && far > 0 && Alpha(area ? -12 : -24) == 0,
                            $"{kind} hover fades outward"
                        );
                        if (area)
                            Test(near < Alpha(radius + 3) / 2, "Area glow is faint outside the ribbon");
                        else
                            Test(
                                near > 200
                                    && Alpha(radius + 4) > 100
                                    && Alpha(radius + 6) > 0
                                    && Alpha(radius + 9) == 0,
                                $"{kind} has a bright core and narrow glow on both sides"
                            );
                    }
                    if (!area)
                        Test(Painted(-radius - 3, -radius - 2) == hovered, $"{kind} opposite hover band");
                    else if (hovered)
                    {
                        // Sample across the inner edge, far enough from the other three walls.
                        var inset = (int)VectorMetrics.AreaInset(Camera.Zoom);
                        var edge = new uint[10];
                        fixed (uint* ptr = edge)
                            image.CopyPixels(new PixelRect(475, 380 + inset - 8, 1, 10), (IntPtr)ptr, 40, 4);
                        Test(
                            (edge[0] >> 24) > (edge[6] >> 24) && edge[6] != 0 && edge[9] == 0,
                            $"Hover fades to the area ribbon edge at zoom {zoom}"
                        );
                    }
                }
            }
            Hover = null;
            Run("Undo");
        }
        Camera.Zoom = originalZoom;
        Program.Log(
            "Way highlights preserve strokes in all four states and match the area ribbon at zooms 19 and 23."
        );
    }

    void CheckRelationSelection(Key outer)
    {
        Key? Pick(Point screen) =>
            Doc
                .Index.Pick(
                    Camera.World(screen),
                    UiMetrics.PickRadius / Camera.Scale,
                    areaInset: VectorMetrics.AreaInset(Camera.Zoom) / Camera.Scale
                )
                ?.Data.Key;
        var corners = new Point[] { new(480, 430), new(520, 430), new(520, 470), new(480, 470) };
        var vertices = corners.Select(p => Doc.Node(Camera.World(p))).ToArray();
        var hole = Doc.Way([.. vertices.Select(n => n.Key.Id), vertices[0].Key.Id], true);
        Commit([.. vertices, hole], hole.Key);
        SelectMany([outer, hole.Key]);
        Run("Combine");
        Test(Selected is { Type: Kind.Relation }, "Combining a courtyard selects its relation");
        var relation = Selected!.Value;
        Select(null);
        HoverAt(new(465, 450));
        Test(Hover?.Data.Key == relation, "Hover inside the multipolygon ribbon");
        CheckCourtyardHighlights(false, true);
        Test(!Doc.Index.Shapes[hole.Key].IsArea && Pick(new(500, 450)) != relation, "Courtyard stays open");
        var boundary = new Point(480, 450);
        Click(new(465, 450));
        Test(Selected == relation, "Select the relation from its ribbon");
        Hover = Doc.Index.RelationShapes[relation];
        CheckCourtyardHighlights(true, true);
        Hover = null;
        CheckCourtyardHighlights(true, false);
        Test(Pick(new(480, 430)) != relation, "Member vertices remain editable");
        Test(Pick(boundary) == relation, "Multipolygon outline is selectable");
        Select(null);
        var start = Doc.Node(Camera.World(new(465, 390)));
        var end = Doc.Node(Camera.World(new(465, 510)));
        var road = Doc.Way([start.Key.Id, end.Key.Id], false) with
        {
            Tags = new Dictionary<string, string> { ["highway"] = "service" },
        };
        Commit([start, end, road], road.Key);
        Select(null);
        HoverAt(new(465, 451));
        Test(Hover?.Data.Key == road.Key, "Road above the ribbon retains hover priority");
        Run("Undo");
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
                && Pick(boundary) != relation,
            "Leaving a role saves it without losing the next field's focus"
        );
        outerRole.Text = "inner";
        outerRole.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Avalonia.Input.Key.Enter });
        Test(Doc.Items[relation].Members[0].Role == "inner", "Enter saves a second role");
        inner.Focus();
        Test(Doc.UndoCount == beforeRole + 2, "Focus loss after Enter does not save twice");
        Run("Undo");
        Run("Undo");
        Test(Pick(boundary) == relation, "Undo restores the courtyard");
        Run("Undo");
        Test(Doc.Find(relation) == null && Pick(boundary) != relation, "Undo removes relation hit target");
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
        foreach (var action in new[] { "Move", "Rotate" })
        {
            var way = Doc.Items[squaredSelection[0]];
            HoverAt(new(550, 450));
            Test(Run(action), $"Begin {action}");
            Doc.Merge([new Feature(Key.N(action == "Move" ? 910001 : 910002), 1, default, [])]);
            RefreshDocument();
            HoverAt(new(500, 500));
            Test(
                Doc.Index.IsHidden(way.Key)
                    && way.Nodes.All(id => Doc.Index.IsHidden(Key.N(id)))
                    && PendingOperation?.PreviewPoints.Count() == way.Nodes.Distinct().Count(),
                $"{action} replaces the original geometry"
            );
            PressMapKey(Avalonia.Input.Key.Escape);
            Test(!Doc.Index.IsHidden(way.Key) && Doc.State == squaredState, $"Cancel {action}");
        }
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
            var start = new Point(300, 350);
            var anchor = Camera.World(start);
            PressAt(start, right: true);
            foreach (var position in new Point[] { new(310, 360), new(330, 370) })
            {
                DragTo(position, right: true);
                Test((Camera.Screen(anchor) - position).ToVector().Length < 0.01, $"Immediate pan in {tool}");
            }
            var end = new Point(340, 380);
            ReleaseAt(end, right: true);
            Test(
                (Camera.Screen(anchor) - end).ToVector().Length < 0.01
                    && ActiveTool == tool
                    && Required<EditingPlugin>().Draft.SequenceEqual(draft)
                    && Doc.State == squaredState
                    && featureMenu == null,
                $"Pan to the release position in {tool}"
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
        var navigation = Required<NavigationPlugin>();
        var start = new Point(300, 260);
        var end = new Point(340, 280);
        PressAt(start, right: true);
        DragTo(end, right: true);
        var center = Camera.Center;
        pointer.Capture(null);
        DragTo(start, right: true);
        ReleaseAt(start, right: true);
        Test(Camera.Center == center, "Capture loss stops the drag at its last position");

        navigation.Zoom(0.1);
        PressAt(start, right: true);
        DragTo(end, right: true);
        var beforeZoom = Camera.Center;
        var scale = Camera.Scale;
        navigation.Zoom(-0.1);
        Test(Camera.Scale < scale && Camera.Center == beforeZoom, "Center zoom preserves the current pan");
        var anchor = Camera.World(end);
        DragTo(start, right: true);
        Test((Camera.Screen(anchor) - start).ToVector().Length < 0.01, "Drag continues at the new scale");
        ReleaseAt(end, right: true);
        Test((Camera.Screen(anchor) - end).ToVector().Length < 0.01, "Release uses the new scale");

        Run("World");
        Test(Camera.Overview, "Switch to world");
        Click(new(300, 260));
        Test(Doc.Changes == count, "Cannot edit an overview tile");
        Camera.Zoom = Camera.EditingZoom;
        View();
        var prior = Camera.Center;
        Test(!Camera.Overview && toolbar.IsVisible, "Editable vectors at zoom 15.5");
        navigation.Zoom(-0.1);
        Test(Camera.Overview && !toolbar.IsVisible, "Tile overview below zoom 15.5");
        navigation.Zoom(0.1);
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
