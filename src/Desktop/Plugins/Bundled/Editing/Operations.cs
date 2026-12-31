using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace AtlasForge;

public sealed partial class EditingPlugin
{
    Feature? extension;
    bool prepend;
    Key? parent;
    bool boxing;
    bool pressedSelection;
    event Action<Editor>? selectionDrag;
    event Action<Editor> ISelectionEditor.SelectionDrag
    {
        add => selectionDrag += value;
        remove => selectionDrag -= value;
    }
    Motion? motion;
    readonly Preview preview = new() { IsHitTestVisible = false };

    void Operations(PluginBuilder p)
    {
        p.Command(bindings.FeatureMenu, e =>
        {
            if (OwnsTool)
                e.OpenFeatureMenu();
        });
        p.Gesture("Feature menu", "Right-click");
        UiIcon MenuIcon(string name) =>
            p.Icon($"editing.{name}", GetType().Assembly, $"AtlasForge.Icons.{name}.svg");

        void Register(Shortcut action)
        {
            p.Command(action, e =>
            {
                if (
                    action == bindings.Place
                    && !OwnsTool
                    && editor.PendingOperation is { CanCommit: true } operation
                )
                    operation.Commit();
                else if (OwnsTool)
                    RunOperation(action);
            });
        }

        void Add(
            Shortcut action,
            int order,
            UiIcon? icon = null,
            string group = "",
            string section = "",
            string? label = null
        )
        {
            Register(action);
            UiIcon? groupIcon = group switch
            {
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
                action == bindings.Delete
            );
        }

        Register(bindings.Place);
        Register(bindings.Follow);
        Add(bindings.ZoomSelection, 15, MenuIcon("zoom"), section: "inspect");
        Add(bindings.Continue, 21, "way");
        Add(bindings.Angles, 69, group: "Geometry", section: "construct");
        p.ContextMenu("editing.drawing", bindings.Angles.Id, bindings.Angles.Name);

        foreach (var action in bindings.Navigation)
            if (action != bindings.ZoomSelection)
                Add(action, 90, group: "Select");
        Add(bindings.Delete, 1000, "delete", label: "Delete", section: "delete");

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
        p.Gesture("Add enclosed features", "Shift + drag");
        p.On(EditorEvent.SelectionChanged, _ =>
        {
            menuSelection = null;
            if (OwnsTool)
                StopPreview();
        });
        p.On(EditorEvent.PointerCaptureLost, _ =>
        {
            pressedSelection = false;
            boxing = false;
            preview.Box = null;
            preview.InvalidateVisual();
        });
        p.On(EditorEvent.DocumentReplaced, _ =>
        {
            menuSelection = null;
            extension = null;
            parent = null;
            StopPreview();
        });
    }

    bool Available(Shortcut action)
    {
        if (editor.Selected is not { } key || editor.Doc.Find(key) is not { } feature)
            return false;
        var selected = Menu;
        if (selected.Relations != 0)
            return action == bindings.ZoomSelection
                && Osm.Parts(editor.Doc, editor.Selection)
                    .Any(f => editor.Doc.Index.Shapes.ContainsKey(f.Key));
        bool single = editor.Selection.Count == 1;
        if (action == bindings.Delete)
            return !selected.HasParents;
        if (!selected.Complete)
            return false;
        if (action == bindings.Angles || action == bindings.ZoomSelection)
            return true;
        if (bindings.Navigation.Contains(action))
            return single && CanNavigate(feature, action);
        if (action == bindings.Continue)
            return selected.Nodes <= 1 && selected.Ways <= 1 && Continuation() != null;
        return false;
    }

    void RunOperation(Shortcut action)
    {
        if (editor.Camera.Overview || Drag != null || boxing || !editor.ApplyPendingEdits())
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
            SetAngles(!angles);
            return;
        }
        if (action == bindings.Place)
        {
            if (editor.ActiveTool != Drawing.Select)
                Place(KeyModifiers.None, 1);
            else
                editor.Select(PickAt(editor.Mouse, KeyModifiers.None)?.Data.Key);
            return;
        }
        if (action == bindings.Follow)
        {
            Follow();
            return;
        }
        if (editor.ActiveTool != Drawing.Select || editor.Selected == null)
            return;
        if (editor.Selection.Any(k => k.Type == Kind.Relation) && action != bindings.ZoomSelection)
            return;
        if (bindings.Navigation.Contains(action))
            NavigateSelection(action);
        else if (action == bindings.Continue)
            ContinueLine();
        else if (action == bindings.Delete)
        {
            var edit = new FeatureEdit(editor.Doc, editor.Selection);
            edit.Delete();
            Save(edit);
        }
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

    void StopPreview()
    {
        pressedSelection = false;
        boxing = false;
        preview.Box = null;
        EndMotion();
        preview.InvalidateVisual();
        RefreshHint();
    }

    Motion ISelectionEditor.BeginMotion(Feature[] nodes) => BeginMotion(nodes);

    Motion BeginMotion(Feature[] nodes)
    {
        editor.Hover = null;
        if (motion != null)
            throw new InvalidOperationException("A motion preview is already active.");
        motion = new Motion(editor.Doc, nodes, RestoreMotion);
        editor.Map.Rebuild(editor.Doc.Index);
        return motion;
    }

    void EndMotion() => motion?.Dispose();

    void RestoreMotion()
    {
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
