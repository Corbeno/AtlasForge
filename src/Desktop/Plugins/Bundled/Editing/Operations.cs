using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using B = AtlasForge.Keybinds;
using Geo = AtlasForge.Core.Geometry;

namespace AtlasForge;

internal sealed partial class EditingPlugin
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
    readonly Preview preview = new() { IsHitTestVisible = false };

    void Operations(PluginBuilder p)
    {
        Shortcut[] actions =
        [
            B.Delete,
            B.Place,
            B.Continue,
            B.Follow,
            B.Split,
            B.Combine,
            B.Disconnect,
            B.Extract,
            B.ExtractOnly,
            B.Reverse,
            B.Square,
            B.Straighten,
            B.Circularize,
            B.ReflectLong,
            B.ReflectShort,
            B.Move,
            B.Rotate,
            B.Copy,
            B.Paste,
            B.ZoomSelection,
            B.Parent,
            B.Child,
            B.CycleParent,
            B.PreviousVertex,
            B.NextVertex,
            B.FirstVertex,
            B.LastVertex,
            B.NudgeUp,
            B.NudgeDown,
            B.NudgeLeft,
            B.NudgeRight,
            B.Grow,
            B.Shrink,
            B.NudgeUpMore,
            B.NudgeDownMore,
            B.NudgeLeftMore,
            B.NudgeRightMore,
            B.GrowMore,
            B.ShrinkMore,
        ];
        p.Command(B.FeatureMenu, e =>
        {
            if (transform == null)
                e.OpenFeatureMenu();
        });
        p.Gesture("Feature menu", "Right-click");
        foreach (var action in actions)
        {
            p.Command(action, _ => RunOperation(action));
            if (action == B.Place || action == B.Follow)
                continue;
            var group =
                action.Section == "Selection" && action != B.ZoomSelection ? "Select"
                : action.Section == "Transform"
                    ? action.Id.StartsWith("Nudge") ? "Nudge"
                        : "Scale"
                : "";
            p.FeatureMenu(
                action.Id,
                action.Name,
                _ => Available(action),
                action == B.Delete ? 1000
                    : group.Length > 0 ? 80
                    : 50,
                group
            );
        }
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
            20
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
        bool single = editor.Selection.Count == 1;
        if (action == B.Paste)
            return clipboard.Length > 0;
        if (action == B.ZoomSelection || action == B.Move || action == B.Copy)
            return true;
        if (action.Section == "Selection")
        {
            if (!single)
                return false;
            if (key.Type == Kind.Way)
                return action == B.Child || action == B.FirstVertex || action == B.LastVertex;
            var parents = Parents(key);
            if (action == B.CycleParent)
                return parents.Length > 1;
            if (action == B.Child || parents.Length == 0)
                return false;
            if (action == B.Parent)
                return true;
            var way = parents.FirstOrDefault(w => w.Key == parent) ?? parents[0];
            var first = way.Nodes[0] == key.Id;
            var last = way.Nodes[way.Closed ? ^2 : ^1] == key.Id;
            if (action == B.FirstVertex)
                return !first;
            if (action == B.LastVertex)
                return !last;
            return way.Closed || (action == B.PreviousVertex ? !first : !last);
        }
        if (
            action.Section == "Transform"
            || action == B.Rotate
            || action == B.ReflectLong
            || action == B.ReflectShort
        )
            return action.Id.StartsWith("Nudge") || !single || key.Type == Kind.Way;
        if (action == B.Combine && single)
            return false;
        if (action == B.Split && single && key.Type == Kind.Way)
            return false;
        if (
            action == B.ExtractOnly
            && !editor.Selection.Any(k => editor.Doc.Users(k).Any(u => u.Type == Kind.Relation))
        )
            return false;
        if (action == B.Circularize && !feature.Closed)
            return false;
        try
        {
            if (action == B.Continue)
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
            || editor.Drag != null
            || boxing
            || draggingSelection
            || !editor.ApplyPendingEdits()
        )
            return;
        try
        {
            if (transform != null)
            {
                if (action == B.Place)
                    AcceptTransform();
                return;
            }
            if (action == B.Place)
            {
                if (editor.Mode != Tool.Select)
                    Place(KeyModifiers.None, 1);
                else
                    editor.Select(
                        editor.Doc.Index.Pick(World, UiMetrics.PickRadius / editor.Camera.Scale)?.Data.Key
                    );
                return;
            }
            if (action == B.Follow)
            {
                Follow();
                return;
            }
            if (editor.Mode != Tool.Select || (editor.Selected == null && action != B.Paste))
                return;
            var edit = new FeatureEdit(editor.Doc, editor.Selection);
            if (action == B.Copy)
            {
                clipboard = edit.Nodes()
                    .Concat(editor.Selection.Select(k => editor.Doc.Items[k]))
                    .DistinctBy(f => f.Key)
                    .ToArray();
                copiedKeys = editor.Selection.ToArray();
                return;
            }
            if (action == B.Paste)
            {
                if (clipboard.Length == 0)
                    return;
                edit.Paste(clipboard, copiedKeys, World);
            }
            else if (action == B.Continue)
            {
                ContinueLine();
                return;
            }
            else if (action == B.ReflectLong || action == B.ReflectShort)
                edit.Transform(points => Geo.Reflect(points, action == B.ReflectLong));
            else if (action.Section == "Selection")
            {
                NavigateSelection(action, edit);
                return;
            }
            else if (action == B.Move || action == B.Rotate)
            {
                pivot = Shape.Extent(edit.Nodes().Select(n => n.Position)).Center;
                anchor = World;
                transform = action;
                RefreshHint();
                ShowPreview();
                return;
            }
            else if (!Stage(edit, action))
            {
                var more = action.Id.EndsWith("More");
                var step = (more ? 10 : 1) / editor.Camera.Scale;
                Point delta = action.Id.Replace("More", "") switch
                {
                    nameof(B.NudgeUp) => new(0, -step),
                    nameof(B.NudgeDown) => new(0, step),
                    nameof(B.NudgeLeft) => new(-step, 0),
                    nameof(B.NudgeRight) => new(step, 0),
                    _ => default,
                };
                if (delta != default)
                    edit.Transform(points => points.Select(p => p + delta).ToArray());
                else
                    edit.Transform(points =>
                    {
                        var center = Shape.Extent(points).Center;
                        var factor = more ? 1.1 : 1.01;
                        if (action == B.Shrink || action == B.ShrinkMore)
                            factor = 1 / factor;
                        return points.Select(p => center + (p - center) * factor).ToArray();
                    });
            }
            Save(edit);
        }
        catch (InvalidOperationException ex)
        {
            _ = editor.Alert(action.Name, ex.Message);
        }
    }

    static bool Stage(FeatureEdit edit, Shortcut action)
    {
        if (action == B.Delete)
            edit.Delete();
        else if (action == B.Split)
            edit.Split();
        else if (action == B.Combine)
            edit.Combine();
        else if (action == B.Reverse)
            edit.Reverse();
        else if (action == B.Disconnect)
            edit.Disconnect();
        else if (action == B.Extract || action == B.ExtractOnly)
            edit.Extract(action == B.Extract);
        else if (action == B.Square || action == B.Straighten || action == B.Circularize)
            edit.Reshape(action);
        else
            return false;
        return true;
    }

    void Save(FeatureEdit edit)
    {
        if (!edit.HasChanges)
            return;
        edit.Apply();
        editor.RefreshDocument();
        editor.SelectMany(edit.Focus);
    }

    Point World => editor.Camera.World(editor.Mouse);

    Point Transformed(Point p) =>
        transform == B.Move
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
        preview.Lines = [];
        preview.InvalidateVisual();
        RefreshHint();
    }

    void ShowPreview()
    {
        if (draggingSelection && !editor.HasDragged)
            return;
        preview.Lines = editor
            .Selection.Where(editor.Doc.Index.Shapes.ContainsKey)
            .Select(k =>
                editor.Doc.Index.Shapes[k].Points.Select(p => editor.Camera.Screen(Transformed(p))).ToArray()
            )
            .ToArray();
        preview.InvalidateVisual();
    }

    sealed class Preview : Control
    {
        public Point[][] Lines = [];
        public Rect? Box;
        readonly Pen pen = new(AtlasForge.Theme.Mint, 2);

        public override void Render(DrawingContext dc)
        {
            if (Box is { } rect)
                dc.DrawRectangle(null, pen, rect);
            foreach (var line in Lines)
            {
                foreach (var p in line)
                    dc.DrawEllipse(AtlasForge.Theme.Mint, null, p, 4, 4);
                for (int i = 1; i < line.Length; i++)
                    dc.DrawLine(pen, line[i - 1], line[i]);
            }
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
