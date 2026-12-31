using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using DrawingContext = Avalonia.Media.DrawingContext;
using Geometry = AtlasForge.Core.Geometry;

namespace AtlasForge;

public sealed partial class RefinementPlugin
{
    static IBrush accent => Theme.Mint;
    readonly Pen hover = new(Brushes.White, 2);
    readonly Pen guide = new(accent, 2, DashStyle.Dash);
    readonly Pen dot = new(Theme.Deep, 1.5);
    Point[] refinementPath = [];
    Point accuracyTarget;
    double tolerance = 1;

    void AdjustTolerance(double factor)
    {
        tolerance = Math.Clamp(tolerance * factor, 0.03125, 128);
        PreviewRefinement();
        editor.Surface.Focus();
    }

    Point[] StageRefinement(RefinementEdit edit)
    {
        if (action == Accuracy)
            return edit.Refine(
                World,
                refinementMods.HasFlag(KeyModifiers.Control),
                refinementMods.HasFlag(KeyModifiers.Alt)
            );
        if (action == Simplify)
        {
            var shape = editor.Doc.Index.Shapes[editor.Selection[0]];
            return edit.Simplify(tolerance / Mercator.Meters(shape.Points[0]));
        }
        return edit.Offset(
            selectedEdge,
            World,
            action == Parallel,
            refinementMods.HasFlag(KeyModifiers.Shift)
        );
    }

    // Only the two incident segments change as the pointer moves. Validate the full way on click.
    void PreviewAccuracy(IReadOnlyList<Point> points)
    {
        if (refinementMods.HasFlag(KeyModifiers.Control))
        {
            var (edge, foot, _) = RefinementEdit.Nearest(points, World);
            accuracyTarget = foot;
            refinementPath = [points[edge - 1], World, points[edge]];
            return;
        }
        var i = RefinementEdit.NearestVertex(points, World);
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
            Cancel();
            return;
        }
        try
        {
            var points = shape.Points;
            if (action == Accuracy)
            {
                PreviewAccuracy(points);
                hint.Text = "Click to move nearest vertex · Ctrl inserts · Alt removes · Esc exits";
            }
            else if (action == SplitMode)
            {
                var (_, q, d) = RefinementEdit.Nearest(points, World);
                if (d <= EdgeRadius)
                    refinementPath = [q];
                hint.Text = "Click a segment to split · Esc cancels";
            }
            else
            {
                var edit = new RefinementEdit(editor.Doc, editor.Selection, true);
                refinementPath = StageRefinement(edit);
                if (action == Simplify)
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
                        $"{action?.Name} · {offset * Mercator.Meters(a):0.##} m · Click to apply"
                        + (action == Extrude ? " · Shift adds corners" : "");
                }
            }
        }
        catch (InvalidOperationException ex)
        {
            hint.Text = ex.Message;
        }
        editor.Surface.InvalidateVisual();
    }

    void DrawRefinement(Editor _, DrawingContext dc)
    {
        if (!IsPending)
            return;
        var cam = editor.Camera;
        for (int i = 1; i < refinementPath.Length; i++)
            dc.DrawLine(guide, cam.Screen(refinementPath[i - 1]), cam.Screen(refinementPath[i]));
        if (refinementPath.Length == 1)
            dc.DrawEllipse(accent, dot, cam.Screen(refinementPath[0]), 5, 5);
        if (action == Accuracy)
            dc.DrawEllipse(null, hover, cam.Screen(accuracyTarget), 7, 7);
    }
}
