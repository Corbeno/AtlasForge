using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Geo = AtlasForge.Core.Geometry;

namespace AtlasForge;

public sealed partial class EditingPlugin
{
    Feature[] clipboard = [];
    Key[] copiedKeys = [];
    Feature? extension;
    bool prepend;
    Key? parent;
    Shortcut? transform;
    Point anchor;
    Point pivot;
    bool boxing;
    bool draggingSelection;
    Motion? motion;
    readonly Preview preview = new() { IsHitTestVisible = false };

    void Operations(PluginBuilder p)
    {
        p.Command(bindings.FeatureMenu, e =>
        {
            if (transform == null)
                e.OpenFeatureMenu();
        });
        p.Gesture("Feature menu", "Right-click");
        UiIcon MenuIcon(string name) =>
            p.Icon($"editing.{name}", GetType().Assembly, $"AtlasForge.Icons.{name}.svg");

        void Register(Shortcut action)
        {
            p.Command(action, e =>
            {
                if (OwnsTool)
                    RunOperation(action);
            });
        }

        void Add(
            Shortcut action,
            int order,
            UiIcon? icon = null,
            string group = "",
            string section = "",
            string? label = null,
            Func<Editor, int?>? promote = null
        )
        {
            Register(action);
            UiIcon? groupIcon = group switch
            {
                "Clipboard" => "copy",
                "Transform" or "Transform/Nudge" or "Transform/Scale" => "move-window",
                "Geometry" => "area",
                "Select" => selectIcon,
                _ => null,
            };
            p.FeatureMenu(
                action.Id,
                label ?? action.Name,
                _ => Available(action),
                order,
                group,
                icon,
                section,
                groupIcon,
                action == bindings.Delete || action == bindings.DeleteSegment,
                promote
            );
        }

        static bool Area(Editor e) =>
            e.Selection.Count == 1
            && e.Selected is { } key
            && e.Doc.Find(key) is { } way
            && e.Doc.IsArea(way);
        var split = MenuIcon("split");
        var combine = MenuIcon("combine");
        AdvancedCommands(p);
        Register(bindings.Place);
        Register(bindings.Follow);
        Add(bindings.ZoomSelection, 15, MenuIcon("zoom"), section: "inspect");
        Add(bindings.Continue, 21, "way");
        Add(bindings.Split, 22, split);
        Add(bindings.Combine, 23, combine);
        Add(bindings.SplitHere, 24, split);
        Add(bindings.Join, 28, "insert");
        Add(bindings.Project, 29, "point");
        Add(bindings.Detach, 30, split);
        Add(bindings.Intersections, 31, "insert");

        Add(bindings.Copy, 40, "copy", "Clipboard", label: "Copy");
        Add(bindings.Paste, 41, MenuIcon("paste"), "Clipboard", label: "Paste");
        Add(bindings.Duplicate, 42, group: "Clipboard");

        Add(bindings.Move, 50, "move-window", "Transform", label: "Move");
        Add(bindings.Rotate, 51, group: "Transform", label: "Rotate");
        Add(bindings.ReflectLong, 52, group: "Transform");
        Add(bindings.ReflectShort, 53, group: "Transform");
        foreach (var action in bindings.Nudges.Keys)
            Add(action, 54, group: "Transform/Nudge");
        foreach (var action in bindings.ScaleFactors.Keys)
            Add(action, 55, group: "Transform/Scale");

        Add(bindings.Accuracy, 60, group: "Geometry");
        Add(bindings.Simplify, 61, group: "Geometry");
        Add(bindings.Straighten, 62, group: "Geometry");
        Add(bindings.Square, 63, "area", "Geometry", promote: e => Area(e) ? 25 : null);
        Add(bindings.Circularize, 64, group: "Geometry");
        Add(bindings.Distribute, 65, group: "Geometry");
        Add(bindings.Extrude, 66, "pop-out", "Geometry", "construct", promote: e => Area(e) ? 26 : null);
        Add(bindings.Parallel, 67, group: "Geometry", section: "construct");
        Add(bindings.Arc, 68, group: "Geometry", section: "construct");
        Add(bindings.Angles, 69, group: "Geometry", section: "construct");
        p.ContextMenu("editing.drawing", bindings.Angles.Id, bindings.Angles.Name);
        Add(bindings.SplitMode, 70, group: "Geometry", section: "topology");
        Add(bindings.Reverse, 71, group: "Geometry", section: "topology");
        Add(bindings.Disconnect, 72, split, "Geometry", "topology", promote: e =>
            e.Selection.All(k => k.Type == Kind.Node) ? 27 : null
        );
        Add(bindings.Extract, 73, group: "Geometry", section: "topology");
        Add(bindings.ExtractOnly, 74, group: "Geometry", section: "topology");
        var delete = MenuIcon("delete");
        Add(bindings.DeleteSegment, 79, delete, "Geometry", "delete");

        foreach (var action in bindings.Navigation)
            if (action != bindings.ZoomSelection)
                Add(action, 90, group: "Select");
        Add(bindings.Delete, 1000, delete, label: "Delete", section: "delete");

        p.Command("editing.insert", _ =>
        {
            if (editor.Selected is { } key && editor.Doc.Index.Shapes.TryGetValue(key, out var shape))
                Insert(shape, World);
        });
        p.FeatureMenu(
            "editing.insert",
            "Insert vertex",
            e =>
                e.Selection.Count == 1
                && e.Selected is { Type: Kind.Way } key
                && e.Doc.Index.Pick(World, UiMetrics.InsertRadius / e.Camera.Scale, waysOnly: true)?.Data.Key
                    == key,
            20,
            icon: "insert"
        );
        p.Add("editing.preview", UiSlot.Map, _ => preview);
        p.Gesture("Toggle selection", "Shift + click");
        p.Gesture("Select enclosed features", "Left drag");
        p.Gesture("Move selection", "Drag selected edge or area");
        p.Gesture("Add enclosed features", "Shift + drag");
        p.On(EditorEvent.SelectionChanged, _ => StopPreview());
        p.On(EditorEvent.DocumentChanged, _ =>
        {
            if (transform != null && IsRefinement(transform))
                StopPreview();
        });
        p.On(EditorEvent.ViewChanged, _ =>
        {
            if (transform != null)
                ShowPreview();
        });
        p.On(EditorEvent.PointerCaptureLost, _ =>
        {
            if (draggingSelection)
                StopPreview();
            boxing = false;
            preview.Box = null;
            preview.InvalidateVisual();
        });
        p.On(EditorEvent.DocumentReplaced, _ =>
        {
            extension = null;
            parent = null;
            StopPreview();
        });
    }

    bool Available(Shortcut action)
    {
        if (editor.Selected is not { } key || editor.Doc.Find(key) is not { } feature || transform != null)
            return false;
        if (editor.Selection.Any(k => k.Type == Kind.Relation))
            return action == bindings.ZoomSelection
                && Osm.Parts(editor.Doc, editor.Selection)
                    .Any(f => editor.Doc.Index.Shapes.ContainsKey(f.Key));
        bool single = editor.Selection.Count == 1;
        if (action == bindings.Paste)
            return clipboard.Length > 0;
        if (action == bindings.Duplicate || action == bindings.Angles)
            return true;
        if (action == bindings.Intersections)
            return !single
                && editor.Selection.All(k => k.Type == Kind.Way && editor.Doc.Index.Shapes.ContainsKey(k));
        if (
            (action == bindings.Join || action == bindings.Project || action == bindings.Detach)
            && !editor.Selection.Any(k => k.Type == Kind.Node)
        )
            return false;
        if (
            action == bindings.Arc
            && !(single && key.Type == Kind.Way && feature.Nodes.Length == 3)
            && !(editor.Selection.Count == 3 && editor.Selection.All(k => k.Type == Kind.Node))
        )
            return false;
        if (action == bindings.Distribute && single && (feature.Closed || feature.Nodes.Length < 3))
            return false;
        if (IsRefinement(action) || action == bindings.DeleteSegment || action == bindings.SplitHere)
        {
            if (
                !single
                || key.Type != Kind.Way
                || feature.Nodes.Length < 2
                || !editor.Doc.Index.Shapes.TryGetValue(key, out var shape)
            )
                return false;
            if (action == bindings.Accuracy || action == bindings.Parallel)
                return true;
            if (action == bindings.Simplify)
                return feature.Nodes.Length > (feature.Closed ? 4 : 2);
            if (action != bindings.Extrude && editor.Doc.IsArea(feature))
                return false;
            if (action == bindings.DeleteSegment && editor.Doc.Users(key).Any(k => k.Type == Kind.Relation))
                return false;
            if (
                (action == bindings.SplitHere || action == bindings.SplitMode)
                && editor
                    .Doc.Users(key)
                    .Any(k =>
                        k.Type == Kind.Relation
                        && editor.Doc.Find(k)?.Get("type")
                            is not ("route" or "restriction" or "boundary" or "multipolygon")
                    )
            )
                return false;
            if (action == bindings.SplitMode)
                return !feature.Closed;
            var (_, q, d) = FeatureEdit.Nearest(shape.Points, World);
            return d <= EdgeRadius
                && (
                    action != bindings.SplitHere
                    || !feature.Closed && q != shape.Points[0] && q != shape.Points[^1]
                );
        }
        if (action == bindings.ZoomSelection || action == bindings.Move || action == bindings.Copy)
            return true;
        if (bindings.Navigation.Contains(action))
            return single && CanNavigate(feature, action);
        if (bindings.Nudges.ContainsKey(action))
            return true;
        if (
            bindings.ScaleFactors.ContainsKey(action)
            || action == bindings.Rotate
            || action == bindings.ReflectLong
            || action == bindings.ReflectShort
        )
            return !single || key.Type == Kind.Way;
        return CanEdit(action, feature, single);
    }

    bool CanEdit(Shortcut action, Feature feature, bool single)
    {
        var key = feature.Key;
        if (action == bindings.Combine && single)
            return false;
        if (action == bindings.Split && single && key.Type == Kind.Way)
            return false;
        if (
            action == bindings.ExtractOnly
            && !editor.Selection.Any(k => editor.Doc.Users(k).Any(u => u.Type == Kind.Relation))
        )
            return false;
        if (action == bindings.Circularize && !feature.Closed)
            return false;
        try
        {
            if (action == bindings.Continue)
            {
                ContinueLine(true);
                return true;
            }
            var edit = new FeatureEdit(editor.Doc, editor.Selection, true);
            return Stage(edit, action) && edit.HasChanges;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    void RunOperation(Shortcut action)
    {
        if (
            editor.Camera.Overview
            || Drag != null
            || boxing
            || draggingSelection
            || !editor.ApplyPendingEdits()
        )
            return;
        try
        {
            DispatchOperation(action);
        }
        catch (InvalidOperationException ex)
        {
            _ = editor.Alert(action.Name, ex.Message);
        }
    }

    void DispatchOperation(Shortcut action)
    {
        if (action == bindings.Angles)
        {
            editor.SetPreference("editing.angles", !Angles);
            RefreshHint();
            editor.Surface.InvalidateVisual();
            return;
        }
        if (action == bindings.Place)
        {
            if (transform != null)
                AcceptTransform();
            else if (editor.ActiveTool != Drawing.Select)
                Place(KeyModifiers.None, 1);
            else
                editor.Select(PickAt(editor.Mouse, KeyModifiers.None)?.Data.Key);
            return;
        }
        if (transform != null)
            return;
        if (action == bindings.Follow)
        {
            Follow();
            return;
        }
        if (editor.ActiveTool != Drawing.Select || (editor.Selected == null && action != bindings.Paste))
            return;
        if (editor.Selection.Any(k => k.Type == Kind.Relation) && action != bindings.ZoomSelection)
            return;
        if (bindings.Navigation.Contains(action))
            NavigateSelection(action);
        else if (action == bindings.Continue)
            ContinueLine();
        else
            EditSelection(action);
    }

    void EditSelection(Shortcut action)
    {
        var edit = new FeatureEdit(editor.Doc, editor.Selection);
        if (action == bindings.Intersections)
        {
            _ = ConfirmIntersections();
            return;
        }
        if (IsRefinement(action))
        {
            if (Available(action))
                StartRefinement(action);
            return;
        }
        if (action == bindings.Copy || action == bindings.Duplicate)
        {
            var source = edit.Nodes()
                .Concat(editor.Selection.Select(k => editor.Doc.Items[k]))
                .DistinctBy(f => f.Key)
                .ToArray();
            var roots = editor.Selection.ToArray();
            if (action == bindings.Duplicate)
            {
                var center = Shape
                    .Extent(source.Where(f => f.Key.Type == Kind.Node).Select(n => n.Position))
                    .Center;
                edit.Paste(source, roots, center + new Point(16, 16) / editor.Camera.Scale);
                Save(edit);
                return;
            }
            clipboard = source;
            copiedKeys = roots;
            return;
        }
        if (action == bindings.Move || action == bindings.Rotate)
        {
            pivot = Shape.Extent(edit.Nodes().Select(n => n.Position)).Center;
            anchor = World;
            transform = action;
            RefreshHint();
            ShowPreview();
            return;
        }
        if (action == bindings.Paste)
        {
            if (clipboard.Length == 0)
                return;
            edit.Paste(clipboard, copiedKeys, World);
        }
        else if (action == bindings.ReflectLong || action == bindings.ReflectShort)
            edit.Transform(points => Geo.Reflect(points, action == bindings.ReflectLong));
        else if (bindings.Nudges.TryGetValue(action, out var pixels))
        {
            var delta = pixels * (1 / editor.Camera.Scale);
            edit.Transform(points => points.Select(p => p + delta).ToArray());
        }
        else if (bindings.ScaleFactors.TryGetValue(action, out var factor))
            edit.Transform(points => ScaleAboutCenter(points, factor));
        else if (!Stage(edit, action))
            return;
        Save(edit);
    }

    static Point[] ScaleAboutCenter(Point[] points, double factor)
    {
        var center = Shape.Extent(points).Center;
        return points.Select(p => center + (p - center) * factor).ToArray();
    }

    bool Stage(FeatureEdit edit, Shortcut action)
    {
        if (action == bindings.Join || action == bindings.Project)
            edit.Connect(action == bindings.Project, EdgeRadius);
        else if (action == bindings.Detach)
            edit.Detach();
        else if (action == bindings.Distribute)
            edit.Distribute();
        else if (action == bindings.Arc)
            edit.Arc();
        else if (action == bindings.SplitHere)
            edit.SplitHere(World, EdgeRadius);
        else if (action == bindings.DeleteSegment)
        {
            if (!Available(action))
                return false;
            edit.DeleteSegment(PointerEdge());
        }
        else if (action == bindings.Delete)
            edit.Delete();
        else if (action == bindings.Split)
            edit.Split();
        else if (action == bindings.Combine)
            edit.Combine();
        else if (action == bindings.Reverse)
            edit.Reverse();
        else if (action == bindings.Disconnect)
            edit.Disconnect();
        else if (action == bindings.Extract || action == bindings.ExtractOnly)
            edit.Extract(action == bindings.Extract);
        else if (action == bindings.Square)
            edit.Reshape(ReshapeMode.Square);
        else if (action == bindings.Straighten)
            edit.Reshape(ReshapeMode.Straighten);
        else if (action == bindings.Circularize)
            edit.Reshape(ReshapeMode.Circularize);
        else
            return false;
        return true;
    }

    void Save(FeatureEdit edit)
    {
        if (!edit.HasChanges)
            return;
        edit.Apply(pluginId);
        editor.RefreshDocument();
        editor.SelectMany(edit.Focus);
    }

    Point World => editor.Camera.World(editor.Mouse);

    Point Transformed(Point p) =>
        transform == bindings.Move
            ? p + (World - anchor)
            : pivot + Geo.Rotate(p - pivot, Geo.Angle(World - pivot) - Geo.Angle(anchor - pivot));

    void AcceptTransform()
    {
        if (transform == null)
            return;
        if (IsRefinement(transform))
        {
            ApplyRefinement();
            return;
        }
        var edit = new FeatureEdit(editor.Doc, editor.Selection);
        try
        {
            edit.Transform(points => points.Select(Transformed).ToArray());
            StopPreview();
            Save(edit);
        }
        catch (InvalidOperationException ex)
        {
            _ = editor.Alert("Cannot transform", ex.Message);
        }
    }

    void StopPreview()
    {
        transform = null;
        refinementPath = [];
        editor.Surface.InvalidateVisual();
        draggingSelection = false;
        boxing = false;
        preview.Box = null;
        EndMotion();
        preview.InvalidateVisual();
        RefreshHint();
    }

    void ShowPreview()
    {
        if (transform != null && IsRefinement(transform))
        {
            PreviewRefinement();
            return;
        }
        if (draggingSelection && !editor.HasDragged)
            return;
        motion ??= BeginMotion(new FeatureEdit(editor.Doc, editor.Selection).Nodes());
        motion.Update(Transformed);
        editor.Map.RequestNextFrameRendering();
        editor.Surface.InvalidateVisual();
    }

    Motion BeginMotion(Feature[] nodes)
    {
        editor.Hover = null;
        var move = new Motion(editor.Doc, nodes);
        editor.Map.Rebuild(editor.Doc.Index);
        return move;
    }

    void EndMotion()
    {
        if (motion == null)
            return;
        motion.Dispose();
        motion = null;
        editor.Map.RequestNextFrameRendering();
        // A commit consumes the dirty cells itself. On cancellation restore them after tool teardown.
        var index = editor.Doc.Index;
        Dispatcher.UIThread.Post(() =>
        {
            if (index == editor.Doc.Index)
                editor.Map.Rebuild(index);
        });
        editor.Surface.InvalidateVisual();
    }

    sealed class Preview : Control
    {
        public Rect? Box;
        readonly Pen pen = new(AtlasForge.Theme.Mint, 2);

        public override void Render(DrawingContext dc)
        {
            if (Box is { } rect)
                dc.DrawRectangle(null, pen, rect);
        }
    }

    void SelectGroup()
    {
        var rect = new Rect(editor.Camera.World(editor.PressPosition), World).Normalize();
        var inside = editor.Doc.Index.Enclosed(rect).ToArray();
        var children = inside.SelectMany(f => f.Nodes).ToHashSet();
        var enclosed = inside
            .Where(f => f.Key.Type == Kind.Way || !children.Contains(f.Key.Id))
            .Select(f => f.Key);
        editor.SelectMany(extendSelection ? editor.Selection.Concat(enclosed) : enclosed);
    }
}
