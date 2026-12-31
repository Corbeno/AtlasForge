using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using static AtlasForge.Ui;
using K = Avalonia.Input.Key;

namespace AtlasForge;

/// <summary>Preview and apply changes to the edges and vertices of one selected way.</summary>
public sealed partial class RefinementPlugin : IAtlasPlugin, IEditorTool, IPendingOperation
{
    const string Tool = "refinement.active";

    static Shortcut Binding(string id, string name, K key) =>
        new("editing." + id, "Geometry", name, ShortcutScope.Editing, [new(key, KeyModifiers.Shift)]);

    readonly Shortcut Accuracy = Binding("accuracy", "Improve way accuracy", K.W);
    readonly Shortcut Simplify = Binding("simplify", "Simplify way", K.Y);
    readonly Shortcut Extrude = Binding("extrude", "Extrude edge", K.U);
    readonly Shortcut Parallel = Binding("parallel", "Parallel way", K.P);
    readonly Shortcut SplitMode = Binding("splitMode", "Split mode", K.T);
    readonly Shortcut SplitHere = Binding("splitHere", "Split here", K.X);
    readonly Shortcut DeleteSegment = Binding("deleteSegment", "Delete segment", K.Delete);

    Editor editor = null!;
    string pluginId = null!;
    Shortcut? action;
    int selectedEdge;
    KeyModifiers refinementMods;
    Point World => editor.Camera.World(editor.Mouse);
    double EdgeRadius => UiMetrics.InsertRadius / editor.Camera.Scale;
    readonly TextBlock hint = T("", UiMetrics.SmallFont, Theme.Text, true);
    Border panel = null!;
    Control toleranceControls = null!;
    Button finish = null!;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        pluginId = p.Id;
        p.On(EditorEvent.Starting, e => editor = e);
        p.Tool(Tool, this, options: new(PreserveSelection: true));
        p.Add("refinement.hint", UiSlot.Map, _ => HintPanel());
        p.Overlay("refinement.preview", 400, DrawRefinement);
        p.On(EditorEvent.ViewChanged, _ =>
        {
            if (IsPending && action != Simplify)
                PreviewRefinement();
        });
        p.On(EditorEvent.SelectionChanged, _ => Cancel());
        p.On(EditorEvent.DocumentChanged, _ => Cancel());

        void Add(Shortcut command, int order, string section = "", UiIcon? icon = null)
        {
            p.Command(command, _ => Run(command));
            p.FeatureMenu(
                command.Id,
                command.Name,
                _ => Available(command),
                order,
                command == SplitHere ? "" : "Geometry",
                icon,
                section,
                "area",
                command == DeleteSegment,
                command == Extrude
                    ? e => e.Selected is { } key && e.Doc.Index.Shapes[key].IsArea ? 26 : null
                    : null
            );
        }
        Add(SplitHere, 24, icon: "split");
        Add(Accuracy, 60);
        Add(Simplify, 61);
        Add(Extrude, 66, "construct", "pop-out");
        Add(Parallel, 67, "construct");
        Add(SplitMode, 70, "topology");
        Add(DeleteSegment, 79, "delete", "delete");
    }

    // The menu asks about several commands targeting the same edge.
    Shape? cachedShape;
    Point pointer;
    (int Index, Point Point, double Distance) edge;

    (int Index, Point Point, double Distance) Nearest(Shape shape)
    {
        if (!ReferenceEquals(cachedShape, shape) || pointer != World)
        {
            cachedShape = shape;
            pointer = World;
            edge = SelectionEdit.Nearest(shape.Points, pointer);
        }
        return edge;
    }

    bool Available(Shortcut command)
    {
        if (
            editor.RequireService<ISelectionEditor>("editing").Current
                is not { Single: true, Complete: true, Ways: 1 } selected
            || selected.First.Nodes.Length < 2
        )
            return false;
        if (command == Accuracy || command == Parallel)
            return true;
        var feature = selected.First;
        if (command == Simplify)
            return feature.Nodes.Length > (feature.Closed ? 4 : 2);
        if (command != Extrude && selected.Areas != 0)
            return false;
        if (command == DeleteSegment && selected.HasParents)
            return false;
        if (command == SplitHere || command == SplitMode)
        {
            if (
                feature.Closed
                || editor
                    .Doc.Users(feature.Key)
                    .Any(k =>
                        k.Type == Kind.Relation
                        && editor.Doc.Find(k)?.Get("type")
                            is not ("route" or "restriction" or "boundary" or "multipolygon")
                    )
            )
                return false;
            if (command == SplitMode)
                return true;
        }
        var shape = editor.Doc.Index.Shapes[feature.Key];
        var (_, q, d) = Nearest(shape);
        return d <= EdgeRadius && (command != SplitHere || q != shape.Points[0] && q != shape.Points[^1]);
    }

    void Run(Shortcut command)
    {
        if (
            !editor.RequireService<ISelectionEditor>("editing").CanEdit
            || !editor.ApplyPendingEdits()
            || !Available(command)
        )
            return;
        if (command == SplitHere || command == DeleteSegment)
        {
            try
            {
                var edit = new RefinementEdit(editor.Doc, editor.Selection);
                if (command == SplitHere)
                    edit.SplitHere(World, EdgeRadius);
                else
                    edit.DeleteSegment(Nearest(editor.Doc.Index.Shapes[editor.Selection[0]]).Index);
                Save(edit);
            }
            catch (InvalidOperationException ex)
            {
                _ = editor.Alert(command.Name, ex.Message);
            }
            return;
        }
        if (command == Parallel || command == Extrude)
            selectedEdge = Nearest(editor.Doc.Index.Shapes[editor.Selection[0]]).Index;
        action = command;
        if (!editor.ActivateTool(Tool))
            action = null;
    }

    Control HintPanel()
    {
        finish = editor.GetShortcut("Finish") is { } shortcut
            ? editor.CommandButton("Finish", "check", shortcut, true)
            : Btn("Finish", Commit, "check", accent: true);
        toleranceControls = Row(3, Btn("−", () => AdjustTolerance(0.5)), Btn("+", () => AdjustTolerance(2)));
        panel = Drawing.Hint(editor, hint, finish, toleranceControls);
        return panel;
    }

    void IEditorTool.Activate(Editor e)
    {
        if (action == null)
        {
            e.FinishTool(preserveSelection: true);
            return;
        }
        refinementMods = KeyModifiers.None;
        panel.IsVisible = true;
        toleranceControls.IsVisible = action == Simplify;
        finish.IsVisible = action != Accuracy && action != SplitMode;
        PreviewRefinement();
    }

    void IEditorTool.Deactivate(Editor e)
    {
        action = null;
        refinementPath = [];
        panel.IsVisible = false;
        e.Surface.InvalidateVisual();
    }

    void IEditorTool.Input(Editor e, RoutedEventArgs args)
    {
        if (args is not PointerEventArgs pointerEvent)
            return;
        var buttons = pointerEvent.GetCurrentPoint(e.Surface).Properties;
        if (
            args is PointerPressedEventArgs
            && buttons.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed
        )
        {
            args.Handled = true;
            refinementMods = pointerEvent.KeyModifiers;
            Commit();
        }
        else if (
            args.RoutedEvent == InputElement.PointerMovedEvent
            && !buttons.IsRightButtonPressed
            && !buttons.IsMiddleButtonPressed
            && action != Simplify
        )
        {
            refinementMods = pointerEvent.KeyModifiers;
            PreviewRefinement();
        }
    }

    bool IsPending => action != null && editor.CurrentTool == this;
    bool IPendingOperation.IsPending => IsPending;
    bool IPendingOperation.CanCommit => IsPending;
    IEnumerable<Point> IPendingOperation.PreviewPoints => refinementPath;

    void IEditorTool.Cancel(Editor e) => Cancel();

    void IPendingOperation.Cancel() => Cancel();

    void Cancel()
    {
        if (!IsPending)
            return;
        editor.FinishTool(preserveSelection: true);
    }

    void IPendingOperation.Commit() => Commit();

    void Commit()
    {
        if (!IsPending || !editor.ApplyPendingEdits() || !IsPending)
            return;
        try
        {
            var edit = new RefinementEdit(editor.Doc, editor.Selection);
            if (action == SplitMode)
                edit.SplitHere(World, EdgeRadius);
            else
                StageRefinement(edit);
            if (!edit.HasChanges)
            {
                if (action != Accuracy)
                    Cancel();
                return;
            }
            bool repeat = action == Accuracy;
            editor.FinishTool(preserveSelection: true);
            if (IsPending)
                return;
            Save(edit);
            if (repeat)
                Run(Accuracy);
        }
        catch (InvalidOperationException ex)
        {
            hint.Text = ex.Message;
        }
    }

    void Save(RefinementEdit edit)
    {
        edit.Apply(pluginId);
        editor.RefreshDocument();
        editor.SelectMany(edit.Focus);
    }
}
