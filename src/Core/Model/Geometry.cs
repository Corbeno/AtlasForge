using Avalonia;

namespace AtlasForge.Core;

/// <summary>Helpers for transforming projected map points. Commit changed node positions separately.</summary>
public static class Geometry
{
    /// <summary>Rotate around the origin by an angle in radians.</summary>
    public static Point Rotate(Point p, double radians)
    {
        var (sin, cos) = Math.SinCos(radians);
        return new(p.X * cos - p.Y * sin, p.Y * cos + p.X * sin);
    }

    /// <summary>Return the angle in radians from the positive X axis to this vector.</summary>
    public static double Angle(Point p) => Math.Atan2(p.Y, p.X);

    /// <summary>Return the distance from the origin in the same units as the input.</summary>
    public static double Length(Point p) => p.ToVector().Length;

    // Test each turn locally so roundoff at Mercator coordinates cannot
    // trigger another adjustment after rotating the squared way back.
    static bool Aligned(Point[] points, bool closed)
    {
        const double tolerance = 1e-7;
        for (int i = closed ? 0 : 1; i < points.Length - (closed ? 0 : 1); i++)
        {
            var a = points[i] - points[(i + points.Length - 1) % points.Length];
            var b = points[(i + 1) % points.Length] - points[i];
            var limit = tolerance * Math.Max(Length(a), Length(b));
            var dot = a.X * b.X + a.Y * b.Y;
            if (Math.Abs(dot) <= limit || (dot > 0 && Math.Abs(a.X * b.Y - a.Y * b.X) <= limit))
                continue;
            return false;
        }
        return true;
    }

    /// <summary>Square a whole way, returning its original points if the fit is unsafe. Omit the duplicate closing node.</summary>
    public static Point[] Square(Point[] points, bool closed)
    {
        var count = points.Length;
        if (count < (closed ? 4 : 3) || Aligned(points, closed))
            return points;

        var edges = closed ? count : count - 1;
        if (DominantAngle(points, edges) is not { } angle)
            return points;
        var origin = points[0];
        var local = points.Select(p => Rotate(p - origin, -angle)).ToArray();
        var horizontal = ClassifyEdges(local, edges);
        if (horizontal == null)
            return points;

        var xs = local.Select(p => p.X).ToArray();
        var ys = local.Select(p => p.Y).ToArray();
        AverageRuns(xs, horizontal, matchHorizontal: false);
        AverageRuns(ys, horizontal, matchHorizontal: true);
        var fit = xs.Select((x, i) => new Point(x, ys[i])).ToArray();
        if (!ValidFit(local, fit, closed))
            return points;

        var result = fit.Select(p => origin + Rotate(p, angle)).ToArray();
        // Match the editor's movement threshold before checking the final coordinates.
        for (int i = 0; i < count; i++)
            if (Length(result[i] - points[i]) <= 1e-8)
                result[i] = points[i];
        return Aligned(result, closed) ? result : points;
    }

    static double? DominantAngle(Point[] points, int edges)
    {
        // Multiplying angles by four makes perpendicular directions equivalent.
        Point sum = default;
        for (int i = 0; i < edges; i++)
        {
            var edge = points[(i + 1) % points.Length] - points[i];
            sum += Rotate(new(Length(edge), 0), 4 * Angle(edge));
        }
        return Length(sum) < 1e-10 ? null : Angle(sum) / 4;
    }

    static bool[]? ClassifyEdges(Point[] local, int edges)
    {
        // Every edge must fit the same axes. Leaving a diagonal unconstrained
        // would change the fitted angle again on the next invocation.
        var horizontal = new bool[edges];
        for (int i = 0; i < edges; i++)
        {
            var d = local[(i + 1) % local.Length] - local[i];
            var x = Math.Abs(d.X);
            var y = Math.Abs(d.Y);
            if (Math.Min(x, y) > Math.Tan(Math.PI / 12) * Math.Max(x, y) || Length(d) < 1e-7)
                return null;
            horizontal[i] = x > y;
        }
        return horizontal.All(h => h == horizontal[0]) ? null : horizontal;
    }

    // Horizontal edges share a Y coordinate, vertical edges share an X coordinate.
    static void AverageRuns(double[] values, bool[] horizontal, bool matchHorizontal)
    {
        // Start just after a break so a run across the ring's origin stays together.
        var first = Array.IndexOf(horizontal, !matchHorizontal) + 1;
        var end = first + values.Length;
        while (first < end)
        {
            var next = first;
            double total = 0;
            while (next < end)
            {
                var vertex = next % values.Length;
                total += values[vertex];
                next++;
                if (vertex == horizontal.Length || horizontal[vertex] != matchHorizontal)
                    break;
            }
            var average = total / (next - first);
            for (var i = first; i < next; i++)
                values[i % values.Length] = average;
            first = next;
        }
    }

    static bool ValidFit(Point[] local, Point[] fit, bool closed)
    {
        var count = fit.Length;
        var edges = closed ? count : count - 1;
        var boxes = new Rect[edges];
        double before = 0;
        double after = 0;
        for (int i = 0; i < edges; i++)
        {
            int next = (i + 1) % count;
            var budget = Length(local[next] - local[i]) * 0.25;
            if (Length(fit[i] - local[i]) > budget || Length(fit[next] - local[next]) > budget)
                return false;

            // Consecutive parallel edges may continue straight, never double back.
            if (closed || i > 0)
            {
                var incoming = fit[i] - fit[(i + count - 1) % count];
                var outgoing = fit[next] - fit[i];
                if (incoming.X * outgoing.X + incoming.Y * outgoing.Y < 0)
                    return false;
            }
            before += local[i].X * local[next].Y - local[i].Y * local[next].X;
            after += fit[i].X * fit[next].Y - fit[i].Y * fit[next].X;
            boxes[i] = new Rect(fit[i], fit[next]).Normalize().Inflate(1e-7);
        }
        if (closed && (Math.Abs(before) < 1e-14 || Math.Abs(after - before) > Math.Abs(before) * 0.1))
            return false;
        return !HasCrossings(boxes, closed);
    }

    static bool HasCrossings(Rect[] boxes, bool closed)
    {
        var edges = boxes.Length;
        // In this frame every segment is axis-aligned. Overlapping bounds
        // therefore detect crossings, touches and coincident segments.
        var order = Enumerable.Range(0, edges).OrderBy(i => boxes[i].Left).ToArray();
        for (int i = 0; i < edges; i++)
        for (int j = i + 1; j < edges; j++)
        {
            var a = order[i];
            var b = order[j];
            if (boxes[b].Left > boxes[a].Right)
                break;
            var gap = Math.Abs(a - b);
            if (gap != 1 && !(closed && gap == edges - 1) && boxes[a].Intersects(boxes[b]))
                return true;
        }
        return false;
    }

    /// <summary>Align at least three ordered points between fixed endpoints. Throws if the line would fold or collapse.</summary>
    public static Point[] Straighten(Point[] points)
    {
        if (points.Length < 3)
            throw new InvalidOperationException("Select at least three points.");
        var a = points[0];
        var d = points[^1] - a;
        var length = Length(d);
        if (length < 1e-9)
            throw new InvalidOperationException("Select an open line or at least three distinct points.");
        var unit = d / length;
        var result = points.ToArray();
        double previous = 0;
        for (int i = 1; i < points.Length - 1; i++)
        {
            var p = points[i] - a;
            var distance = p.X * unit.X + p.Y * unit.Y;
            if (distance <= previous || distance >= length)
                throw new InvalidOperationException("Straightening would fold or collapse this line.");
            result[i] = a + unit * distance;
            previous = distance;
        }
        return result;
    }

    /// <summary>Mirror points around an axis through the shape. Use true for its long axis or false for the perpendicular axis.</summary>
    public static Point[] Reflect(Point[] points, bool longer)
    {
        var center = Shape.Extent(points).Center;
        var local = points.Select(p => p - center).ToArray();
        var axis = 0.5 * Math.Atan2(local.Sum(p => 2 * p.X * p.Y), local.Sum(p => p.X * p.X - p.Y * p.Y));
        if (!longer)
            axis += Math.PI / 2;
        var aligned = local.Select(p => Rotate(p, -axis)).ToArray();
        var y = Shape.Extent(aligned).Center.Y;
        return aligned.Select(p => center + Rotate(new(p.X, 2 * y - p.Y), axis)).ToArray();
    }
}
