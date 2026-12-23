using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using static AtlasForge.Ui;
using K = Avalonia.Input.Key;

namespace AtlasForge;

/// <summary>Trace building footprints with a reference wall or a freehand outline.</summary>
public sealed partial class BuildingsPlugin : IAtlasPlugin, IAreaDrawing, IEditorTool, IPendingOperation
{
    internal const string ModeId = "buildings.trace";
    internal const string ToolId = "buildings.rectangle";
    const string AreaId = "buildings.squared-area";
    readonly Shortcut squaredArea = new(
        AreaId,
        "Buildings",
        "Draw squared area",
        ShortcutScope.Editing,
        [new(K.D4)]
    );
    readonly Shortcut rectangle = new(
        ToolId,
        "Buildings",
        "Draw rectangle",
        ShortcutScope.Editing,
        [new(K.D5)]
    );
    readonly Shortcut square = new(
        "buildings.square",
        "Buildings",
        "Toggle auto-square",
        ShortcutScope.Editing,
        [new(K.Q, KeyModifiers.Shift)]
    );
    readonly List<Point> anchors = [];
    bool bypassAlignment;
    readonly Pen guide = new(Theme.Mint, 2);
    readonly Pen raw = new(Brushes.White, 1, DashStyle.Dash);
    Editor editor = null!;
    Dictionary<string, string> tags = new() { { "building", "yes" } };
    bool autoSquare = true;
    bool merge = true;
    Footprints footprints = new();
    Border hintBox = null!;
    TextBlock hint = null!;

    /// <inheritdoc/>
    public void Configure(PluginBuilder plugin)
    {
        var squaredIcon = plugin.Icon(AreaId, GetType().Assembly, "AtlasForge.Icons.squared-area.svg");
        plugin.Mode(new(ModeId, "Buildings", "Trace and tag building footprints", "home", ToolId), mode =>
        {
            editor = mode.Editor;
            var factory = editor.RequireService<IAreaToolFactory>("editing");
            mode.Tool(AreaId, factory.CreateAreaTool(this), new() { DiscardOnModeSwitch = true });
            mode.Command(AreaId, e => e.ActivateTool(AreaId), squaredArea);
            mode.Tool(ToolId, this, new(PreserveSelection: true) { DiscardOnModeSwitch = true });
            mode.Command(ToolId, e => e.ActivateTool(ToolId), rectangle);
            mode.Command(square.Id, _ => squareToggle.IsChecked = !autoSquare, square);
            mode.Hide("drawing");
            mode.Control(UiSlot.Tools, BuildingToolbar(mode, squaredIcon));
            hint = Note("");
            hintBox = Card(hint);
            hintBox.HorizontalAlignment = HorizontalAlignment.Center;
            hintBox.VerticalAlignment = VerticalAlignment.Bottom;
            hintBox.Margin = new(0, 0, 0, 46);
            mode.Control(UiSlot.Map, hintBox);
            mode.OnExit(editor.RegisterOverlay(plugin, "buildings.preview", 410, Draw).Dispose);
            mode.OnExit(() =>
            {
                pickerMenu.Hide();
                pickerMenu.Opening -= OpenPicker;
            });
        });
        plugin.On(EditorEvent.ToolChanged, e =>
        {
            if (e.ActiveMode?.Id == ModeId)
                Highlight(e.ActiveTool);
        });
        plugin.On(EditorEvent.DocumentReplaced, _ => footprints = new());
        foreach (var command in new[] { "Undo", "RemoveLast" })
            plugin.WrapCommand(command, (e, next, _) =>
            {
                if (e.CurrentTool != this || anchors.Count == 0)
                    return next();
                anchors.RemoveAt(anchors.Count - 1);
                Update();
                return Task.CompletedTask;
            });
    }

    IReadOnlyDictionary<string, string> IAreaDrawing.Tags => tags;
    bool IAreaDrawing.SelectAfterDrawing => false;

    bool IAreaDrawing.KeepActiveAfterDrawing => true;

    Point IAreaDrawing.Project(IReadOnlyList<Feature> draft, Point target)
    {
        if (!autoSquare || draft.Count < 2)
            return target;
        var last = draft[^1].Position;
        var end = Walls.Square(draft[^2].Position, last, target);
        return draft.Count < 3 ? end : Walls.SnapClosure(draft[0].Position, last, end, editor.Camera.Scale);
    }

    Point? IAreaDrawing.ClosingCorner(IReadOnlyList<Feature> draft)
    {
        if (!autoSquare || draft.Count < 3)
            return null;
        var a = draft[^2].Position;
        var b = draft[^1].Position;
        var start = draft[0].Position;
        if (a == b)
            return null;
        var corner = start - (Walls.Along(b, start, b - a) - b);
        if ((corner - start).ToVector().Length < 1e-6 || (corner - b).ToVector().Length < 1e-6)
            return null;
        return corner;
    }

    Point? Reference()
    {
        if (
            editor.Selection.Count != 1
            || editor.Selected is not { } key
            || !editor.Doc.Index.Shapes.TryGetValue(key, out var s)
            || !s.Data.Closed
            || !Osm.IsBuilding(s.Data)
        )
            return null;
        var axis = s.Points.Zip(s.Points.Skip(1), (a, b) => b - a).MaxBy(p => p.ToVector().Length);
        return axis == default ? null : axis;
    }

    Point? SnappedPoint(out bool atCorner)
    {
        atCorner = false;
        if (bypassAlignment)
            return null;
        var camera = editor.Camera;
        var target = camera.World(editor.Mouse);
        return anchors.Count switch
        {
            0 => Walls.SnapPosition(editor.Doc.Index, target, camera.Scale),
            1 when Reference() == null => Walls.Snap(
                editor.Doc.Index,
                anchors[0],
                target,
                camera.Scale,
                out atCorner
            ),
            _ => null,
        };
    }

    Point[] Corners()
    {
        if (anchors.Count == 0)
            return [];
        var target = editor.Camera.World(editor.Mouse);
        if (anchors.Count == 2)
            return Walls.Rectangle(anchors[0], anchors[1], target);
        return Reference() is { } axis
            ? Walls.Rectangle(anchors[0], Walls.Along(anchors[0], target, axis), target)
            : [];
    }

    void Update()
    {
        hint.Text =
            anchors.Count == 0
                ? (Reference() != null ? "Click first corner · Aligned to selection" : "Click first corner")
            : anchors.Count == 2 ? "Click opposite wall"
            : Reference() != null ? "Click opposite corner"
            : "Click end of first wall";
        editor.Surface.InvalidateVisual();
    }

    void IEditorTool.Activate(Editor e)
    {
        e.Surface.Cursor = new(StandardCursorType.Cross);
        hintBox.IsVisible = true;
        Update();
    }

    void IEditorTool.Deactivate(Editor e)
    {
        anchors.Clear();
        hintBox.IsVisible = false;
        e.Surface.InvalidateVisual();
    }

    void IEditorTool.Input(Editor e, RoutedEventArgs args)
    {
        if (args is PointerEventArgs pointer)
            bypassAlignment = pointer.KeyModifiers.HasFlag(KeyModifiers.Alt);
        if (args is PointerEventArgs p && p.RoutedEvent == InputElement.PointerMovedEvent)
        {
            if (anchors.Count > 0)
            {
                var corners = Corners();
                if (corners.Length == 4)
                {
                    var meters = Mercator.Meters(corners[0]);
                    var width = (corners[1] - corners[0]).ToVector().Length * meters;
                    var depth = (corners[3] - corners[0]).ToVector().Length * meters;
                    hint.Text = $"{width:F1} × {depth:F1} m · Click to finish";
                }
                else
                    Update();
            }
            e.Surface.InvalidateVisual();
            return;
        }
        if (
            args is not PointerPressedEventArgs press
            || press.GetCurrentPoint(e.Surface).Properties.PointerUpdateKind
                != PointerUpdateKind.LeftButtonPressed
        )
            return;
        args.Handled = true;
        if (!e.ApplyPendingEdits())
            return;
        if (anchors.Count == 0 || anchors.Count == 1 && Reference() == null)
        {
            var world = SnappedPoint(out _) ?? e.Camera.World(e.Mouse);
            if (anchors.Count == 0 || (world - anchors[0]).ToVector().Length * e.Camera.Scale >= 1)
                anchors.Add(world);
            Update();
            return;
        }
        Complete();
    }

    void Draw(Editor e, DrawingContext dc)
    {
        if (e.CurrentTool != this)
            return;
        if (anchors.Count == 0)
        {
            if (e.Surface.IsPointerOver && SnappedPoint(out _) is { } start)
            {
                var position = e.Camera.Screen(start);
                dc.DrawLine(raw, e.Mouse, position);
                dc.DrawEllipse(Theme.Mint, null, position, 4, 4);
            }
            return;
        }
        var corners = Corners();
        var first = e.Camera.Screen(anchors[0]);
        dc.DrawEllipse(Theme.Mint, null, first, 4, 4);
        if (corners.Length == 0)
        {
            if (SnappedPoint(out var atCorner) is { } snapped)
            {
                var end = e.Camera.Screen(snapped);
                dc.DrawLine(raw, e.Mouse, end);
                dc.DrawLine(guide, first, end);
                dc.DrawEllipse(Theme.Mint, null, end, 4, 4);
                if (atCorner)
                    dc.DrawEllipse(null, guide, end, 9, 9);
            }
            else
                dc.DrawLine(guide, first, anchors.Count == 2 ? e.Camera.Screen(anchors[1]) : e.Mouse);
            return;
        }
        var plan = footprints.Preview(e.Doc, corners, tags, merge);
        void Ring(Point[] points, Pen pen)
        {
            var previous = e.Camera.Screen(points[^1]);
            foreach (var p in points)
            {
                var next = e.Camera.Screen(p);
                dc.DrawLine(pen, previous, next);
                previous = next;
            }
        }
        if (plan?.Joined.Count > 0)
            Ring(corners, raw);
        Ring(plan?.Points ?? corners, guide);
    }

    void Complete()
    {
        var corners = Corners();
        if (corners.Length == 0)
            return;
        var plan = footprints.Preview(editor.Doc, corners, tags, merge);
        if (plan == null)
        {
            hint.Text = "Cannot make a simple outline · Adjust the wall or disable merging";
            return;
        }
        var edit = footprints.Stage(editor.Doc, plan, tags);
        editor.Commit(edit, editor.Selection);
        anchors.Clear();
        Update();
    }

    bool IPendingOperation.IsPending => anchors.Count != 0;
    bool IPendingOperation.CanCommit => Corners().Length == 4;
    IEnumerable<Point> IPendingOperation.PreviewPoints => anchors;

    void IPendingOperation.Commit() => Complete();

    void IPendingOperation.Cancel()
    {
        anchors.Clear();
        Update();
    }

    void IEditorTool.Cancel(Editor e)
    {
        if (anchors.Count > 0)
            ((IPendingOperation)this).Cancel();
        else
            e.FinishTool();
    }
}
