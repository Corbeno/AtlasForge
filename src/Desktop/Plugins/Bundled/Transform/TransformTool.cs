using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AtlasForge;

internal sealed class TransformTool : IEditorTool, IPendingOperation
{
    internal const string Move = "transform.move";
    internal const string Rotate = "transform.rotate";
    internal Action<string?>? ShowHint;
    Editor editor = null!;
    MenuSelection? selection;
    Feature[] nodes = [];
    Motion? motion;
    Point anchor;
    Point pivot;
    bool dragging;

    public void Start(Editor e, MenuSelection selection, string mode, bool drag = false)
    {
        if (IsPending)
            return;
        this.selection = selection;
        dragging = drag;
        if (!e.ActivateTool(mode))
            this.selection = null;
    }

    public void Activate(Editor e)
    {
        if (selection == null)
        {
            e.FinishTool(preserveSelection: true);
            return;
        }
        editor = e;
        nodes = new TransformEdit(selection).Nodes();
        pivot = Shape.Extent(nodes.Select(n => n.Position)).Center;
        anchor = e.Camera.World(dragging ? e.PressPosition : e.Mouse);
        motion = e.RequireService<ISelectionEditor>("editing").BeginMotion(nodes);
        if (!dragging)
            ShowHint?.Invoke(e.ActiveTool);
        Update(e);
    }

    public void Deactivate(Editor e)
    {
        motion?.Dispose();
        motion = null;
        selection = null;
        nodes = [];
        ShowHint?.Invoke(null);
    }

    public void Input(Editor e, RoutedEventArgs args)
    {
        if (args is PointerEventArgs move && args.RoutedEvent == InputElement.PointerMovedEvent)
        {
            var buttons = move.GetCurrentPoint(e.Surface).Properties;
            if (!buttons.IsRightButtonPressed && !buttons.IsMiddleButtonPressed)
                Update(e);
            return;
        }
        if (
            dragging
                ? args is PointerReleasedEventArgs { InitialPressMouseButton: MouseButton.Left }
                : args is PointerPressedEventArgs press
                    && press.GetCurrentPoint(e.Surface).Properties.PointerUpdateKind
                        == PointerUpdateKind.LeftButtonPressed
        )
        {
            args.Handled = true;
            Commit();
        }
    }

    public void CaptureLost(Editor e)
    {
        if (dragging)
            Cancel();
    }

    Func<Point, Point> Projection() =>
        TransformEdit.Projection(
            editor.ActiveTool == Rotate,
            pivot,
            anchor,
            editor.Camera.World(editor.Mouse)
        );

    public void Update(Editor e)
    {
        if (motion == null)
            return;
        motion.Update(Projection());
        e.Map.RequestNextFrameRendering();
        e.Surface.InvalidateVisual();
    }

    public bool IsPending => motion != null;
    public bool CanCommit => IsPending;
    public IEnumerable<Point> PreviewPoints => motion?.PreviewPoints ?? [];
    public (Cell Cell, Mesh Mesh)? PreviewMesh => motion?.Preview(editor.Map.BuildMesh);

    public void CancelIfActive(Editor e)
    {
        if (e.CurrentTool == this)
            Cancel();
    }

    public void Cancel(Editor e) => Cancel();

    public void Cancel()
    {
        if (!IsPending)
            return;
        editor.FinishTool(preserveSelection: true);
    }

    public void Commit()
    {
        if (selection is not { } start || !editor.ApplyPendingEdits() || start != selection)
            return;
        try
        {
            // Merge only inserts missing objects. All other changes cancel the gesture.
            var current = new TransformEdit(start);
            current.ApplyPreview(nodes, Projection());
            editor.FinishTool(preserveSelection: true);
            if (editor.CurrentTool == this)
                return;
            if (current.HasChanges)
            {
                current.Apply("transform");
                editor.RefreshDocument();
                editor.SelectMany(current.Focus);
            }
        }
        catch (InvalidOperationException ex)
        {
            Cancel();
            _ = editor.Alert("Cannot transform", ex.Message);
        }
    }
}
