using Avalonia;
using Avalonia.Media;

namespace AtlasForge;

// Clip before widening or dashing. A drawing-context clip still makes the
// backend measure and stroke every offscreen dash on a continent-sized way.
internal static class HighlightClip
{
    internal static StreamGeometry Path(ReadOnlySpan<Point> points, bool area, Rect bounds)
    {
        var path = new StreamGeometry();
        using var g = path.Open();
        Append(g, points, area, bounds);
        return path;
    }

    internal static void Append(StreamGeometryContext g, ReadOnlySpan<Point> points, bool area, Rect bounds)
    {
        if (points.Length < 2)
            return;
        if (area)
        {
            var ring = ClipRing(points, bounds);
            if (ring.Count > 2)
            {
                g.BeginFigure(ring[0], true);
                for (int i = 1; i < ring.Count; i++)
                    g.LineTo(ring[i]);
                g.EndFigure(true);
            }
            return;
        }

        bool drawing = false;
        for (int i = 1; i < points.Length; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            if (!ClipSegment(ref a, ref b, bounds))
                continue;
            if (!drawing)
                g.BeginFigure(a, false);
            g.LineTo(b);
            drawing = bounds.Contains(points[i]);
            if (!drawing)
                g.EndFigure(false);
        }
        if (drawing)
            g.EndFigure(false);
    }

    // Intersect the segment's parameter range with both coordinate slabs.
    internal static bool ClipSegment(ref Point a, ref Point b, Rect bounds)
    {
        double start = 0;
        double end = 1;
        var delta = b - a;
        if (
            !Intersect(a.X, delta.X, bounds.Left, bounds.Right)
            || !Intersect(a.Y, delta.Y, bounds.Top, bounds.Bottom)
        )
            return false;
        if (end < 1)
            b = a + delta * end;
        if (start > 0)
            a += delta * start;
        return true;

        bool Intersect(double origin, double direction, double low, double high)
        {
            if (direction == 0)
                return origin >= low && origin <= high;
            var first = (low - origin) / direction;
            var last = (high - origin) / direction;
            start = Math.Max(start, Math.Min(first, last));
            end = Math.Min(end, Math.Max(first, last));
            return start <= end;
        }
    }

    // Sutherland-Hodgman preserves the inside of concave areas. New closing
    // edges lie on the padded boundary, beyond the visible glow and stroke.
    internal static List<Point> ClipRing(ReadOnlySpan<Point> points, Rect bounds)
    {
        List<Point> input = [.. points];
        List<Point> output = [];
        Clip(p => p.X - bounds.Left);
        Clip(p => bounds.Right - p.X);
        Clip(p => p.Y - bounds.Top);
        Clip(p => bounds.Bottom - p.Y);
        return input;

        void Clip(Func<Point, double> distance)
        {
            if (input.Count == 0)
                return;
            output.Clear();
            var a = input[^1];
            var from = distance(a);
            foreach (var b in input)
            {
                var to = distance(b);
                if ((from < 0) != (to < 0))
                    output.Add(a + (b - a) * (from / (from - to)));
                if (to >= 0)
                    output.Add(b);
                a = b;
                from = to;
            }
            (input, output) = (output, input);
        }
    }
}
