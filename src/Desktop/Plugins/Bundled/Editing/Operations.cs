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

        void Add(Shortcut action, int order, UiIcon? icon = null, string group = "")
        {
            Register(action);
            p.FeatureMenu(action.Id, action.Name, _ => Available(action), order, group, icon);
        }

        Register(bindings.Place);
        Register(bindings.Follow);
        Add(bindings.Copy, 13, "copy");
        Add(bindings.Paste, 14, MenuIcon("paste"));
        Add(bindings.ZoomSelection, 15, MenuIcon("zoom"));
        Add(bindings.Continue, 21, "way");
        Add(bindings.Split, 22, MenuIcon("split"));
        Add(bindings.Combine, 23, MenuIcon("combine"));

        Add(bindings.Move, 39, "move-window", group: "Transform");
        Add(bindings.Rotate, 40, group: "Transform");
        Add(bindings.ReflectLong, 41, group: "Transform");
        Add(bindings.ReflectShort, 42, group: "Transform");
        Add(bindings.Square, 43, group: "Transform");
        Add(bindings.Straighten, 44, group: "Transform");
        Add(bindings.Circularize, 45, group: "Transform");
        Add(bindings.Reverse, 50, group: "Geometry");
        Add(bindings.Disconnect, 51, group: "Geometry");
        Add(bindings.Extract, 52, group: "Geometry");
        Add(bindings.ExtractOnly, 53, group: "Geometry");
        foreach (var action in bindings.Nudges.Keys)
            Add(action, 60, group: "Nudge");
        foreach (var action in bindings.ScaleFactors.Keys)
            Add(action, 61, group: "Scale");
        foreach (var action in bindings.Navigation)
            if (action != bindings.ZoomSelection)
                Add(action, 62, group: "Select");
        Add(bindings.Delete, 1000, MenuIcon("delete"));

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
        if (action == bindings.Copy)
        {
            clipboard = edit.Nodes()
                .Concat(editor.Selection.Select(k => editor.Doc.Items[k]))
                .DistinctBy(f => f.Key)
                .ToArray();
            copiedKeys = editor.Selection.ToArray();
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
        if (action == bindings.Delete)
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
        draggingSelection = false;
        boxing = false;
        preview.Box = null;
        EndMotion();
        preview.InvalidateVisual();
        RefreshHint();
    }

    void ShowPreview()
    {
        if (draggingSelection && !editor.HasDragged)
            return;
        motion ??= BeginMotion(new FeatureEdit(editor.Doc, editor.Selection).Nodes());
        motion.Update(Transformed);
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
