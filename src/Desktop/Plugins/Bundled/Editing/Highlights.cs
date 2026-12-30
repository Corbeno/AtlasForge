using Avalonia;
using Avalonia.Media;

namespace AtlasForge;

public sealed partial class EditingPlugin
{
    static IBrush accent => Theme.Mint;

    static IBrush Ink(string hex) => new SolidColorBrush(Color.Parse("#" + hex));

    readonly IBrush wash = Ink("3060E2BF");
    readonly Pen selectedFill = new(Ink("3060E2BF"), lineJoin: PenLineJoin.Round);
    readonly Pen hoverFill = new(Ink("28FFFFFF"), lineJoin: PenLineJoin.Round);
    readonly Pen selected = new(accent, 3);
    readonly Pen hover = new(Brushes.White, 2);
    readonly Pen guide = new(accent, 2, DashStyle.Dash);
    readonly Pen dot = new(Theme.Deep, 1.5);
    readonly Pen rim = new(accent, 2);

    readonly SelectionView selectionView = new();

    const int BulkSelectionThreshold = 200;
    const double SelectionPadding = 12;
    const double BulkPointSpacing = 3;

    void DrawSelection(Editor host, DrawingContext dc)
    {
        var cam = editor.Camera;
        if (cam.Overview)
            return;
        // The geometry clip keeps only the inner half of the stroke.
        selectedFill.Thickness = hoverFill.Thickness = 2 * RenderMetrics.AreaInset(cam.Zoom);
        if (motion != null)
        {
            if (previewSnap is { } snap)
                DrawFeatureParts(dc, snap.Shape.Data.Key);
            foreach (var way in motion.Ways)
                DrawOutline(dc, way, true);
            foreach (var point in motion.Positions.Values)
                DrawVertex(dc, cam.Screen(point), true);
            return;
        }
        if (editor.Hover is { } hoverShape && !editor.Selection.Contains(hoverShape.Data.Key))
            DrawFeatureParts(dc, hoverShape.Data.Key);
        var parts = VisibleSelection();
        if (parts.Count > BulkSelectionThreshold)
            DrawBulkSelection(dc, parts);
        else
            DrawDetailedSelection(dc, parts);
        if (memberPreview is { } previewKey)
            DrawFeatureParts(dc, previewKey);
        DrawHoverHandles(dc);
    }

    void DrawRelationBand(DrawingContext dc, Key key, Pen pen)
    {
        if (
            key.Type != Kind.Relation
            || editor.Doc.Index.RelationShapes.GetValueOrDefault(key)
                is not MultipartShape { IsArea: true } geometry
        )
            return;
        if (!geometry.Paths.IsEmpty)
        {
            // Fill all strips together so overlapping joins receive the wash once.
            var band = new StreamGeometry();
            using (var g = band.Open())
            {
                g.SetFillRule(FillRule.NonZero);
                foreach (var points in geometry.Paths)
                    AddOpenBand(g, points.AsSpan(), pen.Thickness / 2);
            }
            dc.DrawGeometry(pen.Brush, null, band);
        }
        if (geometry.Rings.IsEmpty)
            return;
        var path = new StreamGeometry();
        using (var g = path.Open())
        {
            g.SetFillRule(FillRule.EvenOdd);
            if (geometry.Inverted)
            {
                var box = new Rect(editor.Camera.Size).Inflate(pen.Thickness + 1);
                g.BeginFigure(box.TopLeft, true);
                g.LineTo(box.TopRight);
                g.LineTo(box.BottomRight);
                g.LineTo(box.BottomLeft);
                g.EndFigure(true);
            }
            foreach (var ring in geometry.Rings)
            {
                g.BeginFigure(editor.Camera.Screen(ring[0]), true);
                for (int i = 1; i < ring.Length - 1; i++)
                    g.LineTo(editor.Camera.Screen(ring[i]));
                g.EndFigure(true);
            }
        }
        DrawInnerBand(dc, path, pen);
    }

    // Each directed edge contributes its right-hand strip and the outside arc at a bend.
    void AddOpenBand(StreamGeometryContext g, ReadOnlySpan<Point> points, double width)
    {
        var a = editor.Camera.Screen(points[0]);
        Vector previous = default;
        for (int i = 1; i < points.Length; i++)
        {
            var b = editor.Camera.Screen(points[i]);
            var d = (b - a).ToVector();
            var length = d.Length;
            if (length == 0)
                continue;
            var normal = new Vector(-d.Y, d.X) * (width / length);
            g.BeginFigure(a, true);
            g.LineTo(b);
            g.LineTo(b + normal);
            g.LineTo(a + normal);
            if (previous.X * normal.Y < previous.Y * normal.X)
                g.ArcTo(a + previous, new Size(width, width), 0, false, SweepDirection.Clockwise);
            g.EndFigure(true);
            previous = normal;
            a = b;
        }
    }

    static void DrawInnerBand(DrawingContext dc, StreamGeometry path, Pen pen)
    {
        using var clip = dc.PushGeometryClip(path);
        dc.DrawGeometry(null, pen, path);
    }

    void DrawFeatureParts(DrawingContext dc, Key key)
    {
        var doc = editor.Doc;
        DrawRelationBand(dc, key, hoverFill);
        foreach (var item in Osm.Parts(doc, [key]))
            if (doc.Index.Shapes.TryGetValue(item.Key, out var shape))
                DrawOutline(dc, shape, false, key.Type != Kind.Relation);
    }

    IReadOnlyList<Shape> VisibleSelection()
    {
        var cam = editor.Camera;
        // Derive the size directly so rounding in world coordinates cannot invalidate a pan.
        var view = new Rect(cam.World(default), cam.Size / cam.Scale);
        return selectionView.Update(editor.Doc, editor.Selection, view.Inflate(SelectionPadding / cam.Scale));
    }

    void DrawDetailedSelection(DrawingContext dc, IReadOnlyList<Shape> parts)
    {
        foreach (var key in editor.Selection)
            DrawRelationBand(dc, key, selectedFill);
        foreach (var shape in parts)
            DrawOutline(dc, shape, true, editor.Selection.Contains(shape.Data.Key));
        foreach (var shape in parts)
            if (shape.Data.Key.Type == Kind.Way)
                DrawHandles(dc, shape);
    }

    void DrawBulkSelection(DrawingContext dc, IReadOnlyList<Shape> parts)
    {
        selectionView.Draw(dc, editor.Camera, editor.RenderScaling, Drag != null, target =>
            DrawBulkGeometry(target, parts)
        );
        if (editor.Hover is { } hit && editor.Selection.Contains(hit.Data.Key))
        {
            if (hit.Data.Key.Type == Kind.Relation)
                DrawRelationBand(dc, hit.Data.Key, selectedFill);
            else
                DrawOutline(dc, hit, true);
            if (hit.Data.Key.Type == Kind.Way)
                DrawHandles(dc, hit);
        }
    }

    void DrawBulkGeometry(DrawingContext target, IReadOnlyList<Shape> parts)
    {
        var cam = editor.Camera;
        // One outline per way still shows its footprint. Reserve full editing detail
        // for the object under the pointer while hundreds of objects are visible.
        var lines = new StreamGeometry();
        var dots = new HashSet<(int, int)>();
        var scale = cam.Scale;
        using (var g = lines.Open())
        {
            foreach (var shape in parts)
            {
                // A footprint smaller than the outline width reads as a point. Avoid
                // drawing thousands of overlapping dots at the same screen location.
                if (
                    shape.Data.Key.Type == Kind.Node
                    || (
                        Drag == null
                        && shape.Box.Width * scale < BulkPointSpacing
                        && shape.Box.Height * scale < BulkPointSpacing
                    )
                )
                {
                    var p = cam.Screen(shape.Box.Center);
                    if (dots.Add(((int)(p.X / BulkPointSpacing), (int)(p.Y / BulkPointSpacing))))
                    {
                        if (shape.Data.Key.Type == Kind.Node)
                            target.DrawEllipse(accent, dot, p, 5, 5);
                        else
                            target.FillRectangle(
                                accent,
                                new Rect(Math.Round(p.X) - 2, Math.Round(p.Y) - 2, 4, 4)
                            );
                    }
                    continue;
                }
                g.BeginFigure(ProjectVertex(shape, 0), false);
                for (int i = 1; i < shape.Points.Length; i++)
                    g.LineTo(ProjectVertex(shape, i));
                g.EndFigure(shape.Data.Closed);
            }
        }
        target.DrawGeometry(null, selected, lines);
    }

    void DrawHoverHandles(DrawingContext dc)
    {
        var doc = editor.Doc;
        if (
            editor.ActiveTool != Drawing.Select
            || Drag != null
            || editor.Hover is not { } target
            || editor.GetService<IVertexDisplay>()?.Nodes == false
        )
            return;
        if (target.Data.Key.Type == Kind.Way)
        {
            if (!editor.Selection.Contains(target.Data.Key))
                DrawHandles(dc, target);
        }
        else
            foreach (var parent in doc.Users(target.Data.Key))
                if (
                    parent.Type == Kind.Way
                    && !editor.Selection.Contains(parent)
                    && doc.Index.Shapes.TryGetValue(parent, out var way)
                )
                    DrawHandles(dc, way);
    }

    void DrawVertex(DrawingContext dc, Point pt, bool active = false) =>
        dc.DrawEllipse(active ? accent : Theme.Text, dot, pt, active ? 5 : 4, active ? 5 : 4);

    Point ProjectVertex(Shape s, int i) =>
        editor.Camera.Screen(
            motion != null && motion.Positions.TryGetValue(s.Data.Nodes[i], out var point)
                ? point
                : s.Points[i]
        );

    void DrawOutline(DrawingContext dc, Shape s, bool focused, bool showBand = true)
    {
        if (s.Points.Length == 1)
        {
            var p = editor.Camera.Screen(s.Points[0]);
            dc.DrawEllipse(wash, focused ? rim : hover, p, 10, 10);
            DrawVertex(dc, p, focused);
            return;
        }
        var path = new StreamGeometry();
        using (var g = path.Open())
        {
            g.BeginFigure(ProjectVertex(s, 0), showBand && s.IsArea);
            for (int i = 1; i < s.Points.Length; i++)
                g.LineTo(ProjectVertex(s, i));
            g.EndFigure(s.Data.Closed);
        }
        if (showBand && s.IsArea)
            DrawInnerBand(dc, path, focused ? selectedFill : hoverFill);
        dc.DrawGeometry(null, focused ? selected : hover, path);
    }

    void DrawHandles(DrawingContext dc, Shape way)
    {
        int count = way.Points.Length - (way.Data.Closed ? 1 : 0);
        for (int i = 0; i < count; i++)
            if (editor.Hover?.Data.Key != Key.N(way.Data.Nodes[i]) && Drag?.Key.Id != way.Data.Nodes[i])
                DrawVertex(dc, editor.Camera.Screen(way.Points[i]));
    }

    void DrawDraft(Editor host, DrawingContext dc)
    {
        var cam = editor.Camera;
        if (cam.Overview)
            return;
        if (previewSnap is { } hit && (Drag != null || DraftPosition(hit) == hit.Position))
        {
            var center = cam.Screen(hit.Position);
            dc.DrawEllipse(null, hover, center, 8, 8);
            dc.DrawEllipse(accent, dot, center, 4, 4);
        }
        if (Draft.Count > 0)
        {
            var points = Draft.Select(n => cam.Screen(n.Position)).ToArray();
            for (int i = 1; i < points.Length; i++)
                dc.DrawLine(selected, points[i - 1], points[i]);
            foreach (var p in points)
                dc.DrawEllipse(accent, dot, p, 5, 5);
            var end = cam.Screen(DraftPosition(previewSnap));
            dc.DrawLine(guide, points[^1], end);
            if (DrawingArea)
            {
                if (AreaDrawing is { } policy && Draft.Count >= 2)
                {
                    var projected = new Feature(default, 0, cam.World(end), []);
                    if (policy.ClosingCorner([.. Draft, projected]) is { } extra)
                    {
                        dc.DrawLine(guide, end, cam.Screen(extra));
                        end = cam.Screen(extra);
                    }
                }
                dc.DrawLine(guide, end, points[0]);
            }
        }
    }
}
