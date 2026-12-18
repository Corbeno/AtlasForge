using Avalonia;

namespace AtlasForge.Core;

public readonly record struct Cell(int X, int Y)
{
    public const int Span = MapDefaults.SpatialCellSize;
    public Point Origin => new(X * Span, Y * Span);

    public static Cell At(Point p) => new((int)Math.Floor(p.X / Span), (int)Math.Floor(p.Y / Span));

    public static IEnumerable<Cell> Over(Rect r)
    {
        var a = At(r.TopLeft);
        var b = At(r.BottomRight);
        for (int y = a.Y; y <= b.Y; y++)
        for (int x = a.X; x <= b.X; x++)
            yield return new(x, y);
    }
}

public record Shape(Feature Data, Point[] Points, Rect Box, bool Shared = false)
{
    public Cell Bucket => Cell.At(Box.Center);

    public static Rect Extent(IEnumerable<Point> points)
    {
        double l = double.MaxValue;
        double t = l;
        double r = double.MinValue;
        double b = r;
        foreach (var p in points)
        {
            l = Math.Min(l, p.X);
            r = Math.Max(r, p.X);
            t = Math.Min(t, p.Y);
            b = Math.Max(b, p.Y);
        }
        return new(l, t, r - l, b - t);
    }

    public static Point Closest(Point p, Point a, Point b)
    {
        var d = b - a;
        double t = ((p.X - a.X) * d.X + (p.Y - a.Y) * d.Y) / Math.Max(1e-15, d.X * d.X + d.Y * d.Y);
        return a + d * Math.Clamp(t, 0, 1);
    }
}

public class SpatialIndex
{
    public readonly Dictionary<Key, Shape> Shapes = new();
    public readonly Dictionary<Cell, Dictionary<Key, Shape>> Buckets = new();
    public readonly HashSet<Cell> Dirty = new();

    // Finer bins for node and segment picking. Keep pathological bounds out of the grid.
    readonly Dictionary<Cell, HashSet<Shape>> bins = new();
    readonly HashSet<Shape> large = new();

    void Bin(Shape s, bool add)
    {
        var rect = new Rect(
            s.Box.TopLeft * MapDefaults.PickGridScale,
            s.Box.Size * MapDefaults.PickGridScale
        );
        if ((rect.Width / Cell.Span + 1) * (rect.Height / Cell.Span + 1) > MapDefaults.MaxPickCells)
        {
            if (add)
                large.Add(s);
            else
                large.Remove(s);
            return;
        }
        foreach (var c in Cell.Over(rect))
        {
            if (add)
            {
                if (!bins.TryGetValue(c, out var bin))
                    bins[c] = bin = new();
                bin.Add(s);
            }
            else if (bins.TryGetValue(c, out var bin) && bin.Remove(s) && bin.Count == 0)
                bins.Remove(c);
        }
    }

    public void Update(Key k, Document doc)
    {
        if (Shapes.Remove(k, out var old))
        {
            Bin(old, false);
            Dirty.Add(old.Bucket);
            var group = Buckets[old.Bucket];
            group.Remove(k);
            if (group.Count == 0)
                Buckets.Remove(old.Bucket);
        }
        if (doc.Find(k) is not { } f)
            return;
        Point[] pts;
        if (k.Type == Kind.Node)
            pts = [f.Position];
        else
        {
            if (f.Nodes.Length < 2)
                return;
            pts = new Point[f.Nodes.Length];
            for (int i = 0; i < pts.Length; i++)
            {
                if (doc.Find(Key.N(f.Nodes[i])) is not { } n)
                    return;
                pts[i] = n.Position;
            }
        }
        var s = new Shape(
            f,
            pts,
            pts.Length == 1 ? new Rect(pts[0], default(Size)) : Shape.Extent(pts),
            k.Type == Kind.Node && doc.Parents.TryGetValue(k, out var parents) && parents.Count > 1
        );
        Shapes[k] = s;
        Bin(s, true);
        if (!Buckets.TryGetValue(s.Bucket, out var bucket))
            Buckets[s.Bucket] = bucket = new();
        bucket.Add(k, s);
        Dirty.Add(s.Bucket);
    }

    /// <summary>Find features entirely inside a selection rectangle in world coordinates.</summary>
    public IEnumerable<Feature> Enclosed(Rect bounds)
    {
        // A contained shape always has its center in the rectangle. Query center
        // buckets once each, falling back to the loaded shapes for very wide views.
        if ((bounds.Width / Cell.Span + 1) * (bounds.Height / Cell.Span + 1) > Buckets.Count)
        {
            foreach (var shape in Shapes.Values)
                if (bounds.Contains(shape.Box))
                    yield return shape.Data;
            yield break;
        }
        foreach (var cell in Cell.Over(bounds))
            if (Buckets.TryGetValue(cell, out var group))
                foreach (var shape in group.Values)
                    if (bounds.Contains(shape.Box))
                        yield return shape.Data;
    }

    public Shape? Pick(Point p, double radius, bool nodesOnly = false, bool waysOnly = false)
    {
        radius = Math.Min(radius, 10);
        Shape? node = null;
        Shape? way = null;
        double bestNode = radius * radius;
        double bestWay = bestNode;
        void Test(Shape s)
        {
            if (!s.Box.Inflate(radius).Contains(p))
                return;
            if (s.Data.Key.Type == Kind.Node)
            {
                if (waysOnly)
                    return;
                var d = s.Points[0] - p;
                var ds = d.X * d.X + d.Y * d.Y;
                if (ds < bestNode)
                {
                    node = s;
                    bestNode = ds;
                }
                return;
            }
            if (nodesOnly)
                return;
            for (int i = 1; i < s.Points.Length; i++)
            {
                var d = Shape.Closest(p, s.Points[i - 1], s.Points[i]) - p;
                var ds = d.X * d.X + d.Y * d.Y;
                if (ds < bestWay)
                {
                    way = s;
                    bestWay = ds;
                }
            }
        }
        foreach (
            var cell in Cell.Over(
                new Rect(
                    (p - new Point(radius, radius)) * MapDefaults.PickGridScale,
                    new Size(radius * 2 * MapDefaults.PickGridScale, radius * 2 * MapDefaults.PickGridScale)
                )
            )
        )
            if (bins.TryGetValue(cell, out var bin))
                foreach (var s in bin)
                    Test(s);
        if (!nodesOnly)
            foreach (var s in large)
                Test(s);
        return node ?? way;
    }
}

// Packed, little-endian normalized RGBA attributes.
