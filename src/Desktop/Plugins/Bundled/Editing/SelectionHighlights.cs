using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace AtlasForge;

public sealed partial class EditingPlugin
{
    Func<Shape, FeatureStyle>? mapStyle;
    const uint HoverGlow = 0x32FFE527;
    const uint OuterGlow = 0x0CFFE527;
    readonly Pen selectionDash = new(Ink("FFE527"), 2, new DashStyle([4, 3], 0));

    // Avalonia dash lengths are multiples of pen thickness. Match both passes in pixels.
    readonly Pen selectionContrast = new(Ink("CC282213"), 4, new DashStyle([2, 1.5], 0));
    readonly Pen envelope = new(Brushes.Black, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

    const int GlowWidth = 8;
    const double LineGlowWidth = 6.5;
    const int LineFade = 12;

    double HighlightClearance(Shape shape)
    {
        var style = (mapStyle ??= editor.StyleResolver())(shape);
        // Reserve the largest rendered radius at high zoom plus the antialiased fringe.
        // Include hidden vertex handles and the casing across gaps in dashed paths.
        if (shape.Data.Key.Type == Kind.Node)
            return Math.Max(5, style.Size * 0.55 + 1);
        return Math.Max(style.Stroke.Width, style.Stroke.Outer) * 0.55 + 1;
    }

    static void AddPointRing(StreamGeometryContext batch, Point center, double clearance)
    {
        var radius = clearance + 6;
        var left = center - new Point(radius, 0);
        var right = center + new Point(radius, 0);
        var size = new Size(radius, radius);
        batch.BeginFigure(left, false);
        batch.ArcTo(right, size, 0, false, SweepDirection.Clockwise);
        batch.ArcTo(left, size, 0, false, SweepDirection.Clockwise);
        batch.EndFigure(true);
    }

    void DrawPointHighlight(
        DrawingContext dc,
        Shape shape,
        Point center,
        bool focused,
        StreamGeometryContext? batch = null
    )
    {
        var clearance = HighlightClearance(shape);
        if (batch != null)
            AddPointRing(batch, center, clearance);
        else if (focused)
        {
            var ring = new StreamGeometry();
            using (var g = ring.Open())
                AddPointRing(g, center, clearance);
            DrawBorder(dc, ring);
        }
        else
        {
            for (int width = GlowWidth; width > 0; width--)
            {
                var radius = clearance + width / 2d;
                dc.DrawEllipse(null, new ImmutablePen(HoverGlow, width), center, radius, radius);
            }
        }
        // Leave existing map symbols visible. Supply a handle for hidden vertices.
        if (!focused && vertexDisplay?.ShowHoverHandles == false)
            return;
        if (
            shape.HoverOnly
            || !editor.HasRenderPass("line")
            || (
                vertexDisplay == null
                    ? shape.Data.Tags.Count == 0
                    : vertexDisplay.NodeDetail(editor.Camera.Zoom) is null or < 1
            )
        )
            DrawVertex(dc, center);
    }

    const double AreaGap = 4;

    void DrawBorder(DrawingContext dc, Avalonia.Media.Geometry border)
    {
        dc.DrawGeometry(null, selectionContrast, border);
        dc.DrawGeometry(null, selectionDash, border);
    }

    void DrawWayHighlight(DrawingContext dc, Shape shape, StreamGeometry path, bool focused)
    {
        var area = shape.IsArea;
        var clearance = HighlightClearance(shape);
        Avalonia.Media.Geometry Outline(double radius)
        {
            envelope.Thickness = radius * 2;
            return path.GetWidenedGeometry(envelope);
        }

        if (focused)
        {
            var border = Outline(clearance + (area ? AreaGap : 6));
            if (area)
                border = new CombinedGeometry(GeometryCombineMode.Union, path, border);
            DrawBorder(dc, border);
            return;
        }

        // Feather only the overlay. Keep all passes off the original stroke and its dash gaps.
        var mask = new CombinedGeometry(
            GeometryCombineMode.Exclude,
            new RectangleGeometry(new Rect(editor.Camera.Size)),
            Outline(clearance)
        );
        using var clip = dc.PushGeometryClip(mask);
        if (!area)
        {
            // Keep a bright core outside the casing before fading on both sides.
            DrawGlow(HoverGlow, clearance + LineGlowWidth, LineFade, 0.5);
            return;
        }
        DrawGlow(OuterGlow, clearance + GlowWidth, GlowWidth);
        // The inside fade ends at the same distance from the way as the map ribbon.
        using var inside = dc.PushGeometryClip(path);
        DrawGlow(HoverGlow, RenderMetrics.AreaInset(editor.Camera.Zoom), GlowWidth);

        void DrawGlow(uint color, double radius, int steps, double spacing = 1)
        {
            // The compositor can retain each draw. Give every layer its own fixed width.
            for (int i = 0; i < steps; i++)
            {
                var tint = area
                    ? color
                    : i switch
                    {
                        0 => 0x0CFFE527u,
                        1 => 0x18FFE527u,
                        2 => 0x24FFE527u,
                        _ => color,
                    };
                var pen = new ImmutablePen(
                    tint,
                    2 * (radius - i * spacing),
                    lineCap: PenLineCap.Round,
                    lineJoin: PenLineJoin.Round
                );
                dc.DrawGeometry(null, pen, path);
            }
        }
    }

    // Batch common four-corner footprints without a path union per building.
    // Fall back to the general outline for concave, degenerate or sharp corners.
    bool AddFootprint(StreamGeometryContext batch, Shape shape)
    {
        if (!shape.IsArea || shape.Points.Length != 5 || !shape.Data.Closed)
            return false;
        Span<Point> corners = stackalloc Point[4];
        for (int i = 0; i < corners.Length; i++)
            corners[i] = ProjectVertex(shape, i);
        if (!OffsetFootprint(corners, HighlightClearance(shape) + AreaGap))
            return false;
        batch.BeginFigure(corners[0], false);
        for (int i = 1; i < corners.Length; i++)
            batch.LineTo(corners[i]);
        batch.EndFigure(true);
        return true;
    }

    internal static bool OffsetFootprint(Span<Point> corners, double gap)
    {
        Span<Vector> normals = stackalloc Vector[4];
        for (int i = 0; i < 4; i++)
        {
            var edge = (corners[(i + 1) % 4] - corners[i]).ToVector();
            if (edge.Length < 0.01)
                return false;
            normals[i] = new Vector(edge.Y, -edge.X) / edge.Length;
        }
        int winding = 0;
        for (int i = 0; i < 4; i++)
        {
            var a = normals[(i + 3) % 4];
            var b = normals[i];
            var turn = a.X * b.Y - a.Y * b.X;
            if (i == 0)
                winding = Math.Sign(turn);
            if (turn * winding < 0.5)
                return false;
            // Intersect the two parallel offsets on the outside of the corner.
            corners[i] += (a + b) * (winding * gap / (1 + a.X * b.X + a.Y * b.Y));
        }
        return true;
    }

    void DrawDirections(DrawingContext dc, Shape way)
    {
        var arrows = new StreamGeometry();
        using (var g = arrows.Open())
        {
            var a = ProjectVertex(way, 0);
            for (int i = 1; i < way.Points.Length; i++)
            {
                var b = ProjectVertex(way, i);
                var delta = (b - a).ToVector();
                a = b;
                if (delta.Length < 32)
                    continue;
                var axis = delta / delta.Length;
                var middle = b - delta / 2;
                var side = new Vector(-axis.Y, axis.X) * 3.5;
                g.BeginFigure(middle + axis * 5, true);
                g.LineTo(middle - axis * 3.5 + side);
                g.LineTo(middle - axis * 3.5 - side);
                g.EndFigure(true);
            }
        }
        dc.DrawGeometry(Theme.Text, dot, arrows);
    }
}
