using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using DrawingContext = Avalonia.Media.DrawingContext;

namespace AtlasForge;

public sealed partial class EditingPlugin
{
    bool Angles => editor.Preferences.Get("editing.angles", false);
    double EdgeRadius => UiMetrics.InsertRadius / editor.Camera.Scale;
    int selectedEdge;
    Point[] refinementPath = [];
    Point accuracyTarget;
    KeyModifiers refinementMods;
    double tolerance = 1;
    Control? toleranceControls;

    int PointerEdge() =>
        FeatureEdit.Nearest(editor.Doc.Index.Shapes[editor.Selection[0]].Points, World).Index;

    bool IsRefinement(Shortcut action) =>
        action == bindings.Extrude
        || action == bindings.Parallel
        || action == bindings.Accuracy
        || action == bindings.SplitMode
        || action == bindings.Simplify;

    async Task ConfirmIntersections()
    {
        var doc = editor.Doc;
        var revision = doc.Revision;
        var selection = editor.Selection;
        try
        {
            var edit = new FeatureEdit(doc, selection);
            edit.Intersections();
            if (!edit.HasChanges)
            {
                await editor.Alert("Add nodes at intersections", "No missing intersections were found.");
                return;
            }
            if (
                await editor.Ask(
                    "Add nodes at intersections",
                    $"Connect {edit.IntersectionCount} crossing(s)? Only continue if they meet at the same level. Check bridges, tunnels and different layers.",
                    "Connect"
                )
                && editor.Doc == doc
                && revision == doc.Revision
                && selection == editor.Selection
            )
                Save(edit);
        }
        catch (InvalidOperationException ex)
        {
            await editor.Alert("Add nodes at intersections", ex.Message);
        }
    }

    void StartRefinement(Shortcut action)
    {
        selectedEdge = PointerEdge();
        refinementMods = KeyModifiers.None;
        transform = action;
        editor.Hover = null;
        RefreshHint();
        ShowPreview();
    }

    void AdjustTolerance(double factor)
    {
        tolerance = Math.Clamp(tolerance * factor, 0.03125, 128);
        PreviewRefinement();
        editor.Surface.Focus();
    }

    Point[] StageRefinement(FeatureEdit edit)
    {
        if (transform == bindings.Accuracy)
            return edit.Refine(
                World,
                refinementMods.HasFlag(KeyModifiers.Control),
                refinementMods.HasFlag(KeyModifiers.Alt)
            );
        if (transform == bindings.Simplify)
        {
            var shape = editor.Doc.Index.Shapes[editor.Selection[0]];
            return edit.Simplify(tolerance / Mercator.Meters(shape.Points[0]));
        }
        return edit.Offset(
            selectedEdge,
            World,
            transform == bindings.Parallel,
            refinementMods.HasFlag(KeyModifiers.Shift)
        );
    }

    // Only the two incident segments change as the pointer moves. Validate the full way on click.
    void PreviewAccuracy(IReadOnlyList<Point> points)
    {
        if (refinementMods.HasFlag(KeyModifiers.Control))
        {
            var (edge, foot, _) = FeatureEdit.Nearest(points, World);
            accuracyTarget = foot;
            refinementPath = [points[edge - 1], World, points[edge]];
            return;
        }
        var i = Enumerable.Range(0, points.Count).MinBy(k => Geometry.Length(points[k] - World));
        accuracyTarget = points[i];
        var closed = points[0] == points[^1];
        var previous =
            i > 0 ? points[i - 1]
            : closed ? points[^2]
            : points[i];
        var next = i + 1 < points.Count ? points[i + 1] : points[i];
        if (refinementMods.HasFlag(KeyModifiers.Alt))
            refinementPath = [previous, next];
        else if (!closed && i == 0)
            refinementPath = [World, next];
        else if (i == points.Count - 1)
            refinementPath = [previous, World];
        else
            refinementPath = [previous, World, next];
    }

    void PreviewRefinement()
    {
        refinementPath = [];
        if (
            editor.Selection.Count != 1
            || !editor.Doc.Index.Shapes.TryGetValue(editor.Selection[0], out var shape)
        )
        {
            StopPreview();
            return;
        }
        try
        {
            var points = shape.Points;
            if (transform == bindings.Accuracy)
            {
                PreviewAccuracy(points);
                hint.Text = "Click to move nearest vertex · Ctrl inserts · Alt removes · Esc exits";
            }
            else if (transform == bindings.SplitMode)
            {
                var (_, q, d) = FeatureEdit.Nearest(points, World);
                if (d <= EdgeRadius)
                    refinementPath = [q];
                hint.Text = "Click a segment to split · Esc cancels";
            }
            else
            {
                var edit = new FeatureEdit(editor.Doc, editor.Selection, true);
                refinementPath = StageRefinement(edit);
                if (transform == bindings.Simplify)
                    hint.Text =
                        $"Tolerance {tolerance:0.###} m · Remove {points.Length - refinementPath.Length} vertices";
                else
                {
                    var a = points[selectedEdge - 1];
                    var b = points[selectedEdge];
                    var offset =
                        Math.Abs((World.X - a.X) * (b.Y - a.Y) - (World.Y - a.Y) * (b.X - a.X))
                        / Geometry.Length(b - a);
                    hint.Text =
                        $"{transform?.Name} · {offset * Mercator.Meters(a):0.##} m · Click to apply"
                        + (transform == bindings.Extrude ? " · Shift adds corners" : "");
                }
            }
        }
        catch (InvalidOperationException ex)
        {
            hint.Text = ex.Message;
        }
        editor.Surface.InvalidateVisual();
    }

    void ApplyRefinement()
    {
        try
        {
            var edit = new FeatureEdit(editor.Doc, editor.Selection);
            if (transform == bindings.SplitMode)
                edit.SplitHere(World, EdgeRadius);
            else
                StageRefinement(edit);
            bool repeat = transform == bindings.Accuracy;
            if (!edit.HasChanges && repeat)
                return;
            StopPreview();
            Save(edit);
            if (repeat)
                StartRefinement(bindings.Accuracy);
        }
        catch (InvalidOperationException ex)
        {
            hint.Text = ex.Message;
        }
    }

    void DrawRefinement(DrawingContext dc)
    {
        var cam = editor.Camera;
        for (int i = 1; i < refinementPath.Length; i++)
            dc.DrawLine(guide, cam.Screen(refinementPath[i - 1]), cam.Screen(refinementPath[i]));
        if (refinementPath.Length == 1)
            dc.DrawEllipse(accent, dot, cam.Screen(refinementPath[0]), 5, 5);
        if (transform == bindings.Accuracy)
            dc.DrawEllipse(null, hover, cam.Screen(accuracyTarget), 7, 7);
    }
}
