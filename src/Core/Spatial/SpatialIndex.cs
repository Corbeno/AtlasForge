using Avalonia;

namespace AtlasForge.Core;

/// <summary>A square of the map used to group geometry for drawing.</summary>
/// <param name="X">Column increasing eastward.</param>
/// <param name="Y">Row increasing southward.</param>
public readonly record struct Cell(int X, int Y)
{
    /// <summary>Width and height of a cell in projected world units.</summary>
    public const int Span = MapDefaults.SpatialCellSize;

    /// <summary>Top-left corner in world coordinates.</summary>
    public Point Origin => new(X * Span, Y * Span);

    /// <summary>Find the cell containing a world position.</summary>
    public static Cell At(Point p) => new((int)Math.Floor(p.X / Span), (int)Math.Floor(p.Y / Span));

    /// <summary>Enumerate cells covering a world rectangle, including its far edges.</summary>
    public static IEnumerable<Cell> Over(Rect r)
    {
        var a = At(r.TopLeft);
        var b = At(r.BottomRight);
        for (int y = a.Y; y <= b.Y; y++)
        for (int x = a.X; x <= b.X; x++)
            yield return new(x, y);
    }
}

/// <summary>Geometry ready for drawing and picking.</summary>
/// <param name="Data">Feature at the time the shape was built.</param>
/// <param name="Points">Projected positions in drawing order.</param>
/// <param name="Box">Bounding rectangle in world coordinates.</param>
/// <param name="WayUses">Number of visits to this node by loaded ways, excluding ring closure.</param>
public record Shape(
    Feature Data,
    System.Collections.Immutable.ImmutableArray<Point> Points,
    Rect Box,
    int WayUses = 0
)
{
    /// <summary>True at a junction between ways or repeated visits within one way.</summary>
    public bool Shared => WayUses > 1;

    /// <summary>True for ordinary vertices and nodes shared only by distinct area boundaries.</summary>
    public bool HoverOnly { get; internal init; } = WayUses == 1;

    /// <summary>Test whether a projected point lies inside a closed ring.</summary>
    public static bool Inside(Point p, ReadOnlySpan<Point> ring)
    {
        bool inside = false;
        for (int i = 1; i < ring.Length; i++)
        {
            var a = ring[i - 1];
            var b = ring[i];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y))
                inside = !inside;
        }
        return inside;
    }

    /// <summary>Area classification captured when this shape was indexed.</summary>
    public bool IsArea { get; init; } = Osm.IsArea(Data);

    /// <summary>Higher values draw above and pick before other areas. The default is zero.</summary>
    public int AreaPriority { get; init; }

    /// <summary>Cell containing the center of the bounding rectangle.</summary>
    public Cell Bucket => Cell.At(Box.Center);

    /// <summary>Compute the smallest rectangle containing a nonempty sequence of points.</summary>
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

    /// <summary>Return the nearest point on the segment from a to b, including its endpoints.</summary>
    public static Point Closest(Point p, Point a, Point b)
    {
        var d = b - a;
        double t = ((p.X - a.X) * d.X + (p.Y - a.Y) * d.Y) / Math.Max(1e-15, d.X * d.X + d.Y * d.Y);
        return a + d * Math.Clamp(t, 0, 1);
    }
}

/// <summary>Geometry lookup for the loaded map. Use Document.Index to query the current document.</summary>
public class SpatialIndex
{
    readonly Dictionary<Key, Shape> shapes = new();

    /// <summary>Drawable features by key. A way with missing nodes may have no shape.</summary>
    public IReadOnlyDictionary<Key, Shape> Shapes { get; }

    /// <summary>Create an empty index. Each document maintains its own index.</summary>
    public SpatialIndex()
    {
        Shapes = shapes.AsReadOnly();
        Dirty = dirty.AsReadOnly();
    }

    readonly Dictionary<Cell, Dictionary<Key, Shape>> Buckets = new();
    readonly HashSet<Cell> dirty = new();

    /// <summary>Cells currently holding shapes.</summary>
    public IEnumerable<Cell> Cells => Buckets.Keys;

    /// <summary>Cells awaiting a mesh rebuild. Inspect this set without clearing it.</summary>
    public IReadOnlySet<Cell> Dirty { get; }

    /// <summary>Copy shapes assigned to this cell by their centers. Shapes can extend outside the cell.</summary>
    public Shape[] CellShapes(Cell cell) =>
        Buckets.TryGetValue(cell, out var bucket) ? bucket.Values.ToArray() : [];

    /// <summary>Mark every occupied cell for rebuilding, for example after changing mesh style.</summary>
    public void InvalidateAll() => dirty.UnionWith(Buckets.Keys);

    /// <summary>Transfer pending mesh updates to the renderer.</summary>
    public Cell[] TakeDirty()
    {
        var cells = dirty.ToArray();
        dirty.Clear();
        return cells;
    }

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

    internal void Update(Key k, Document doc)
    {
        if (shapes.Remove(k, out var old))
        {
            Bin(old, false);
            dirty.Add(old.Bucket);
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
        int uses = k.Type == Kind.Node ? doc.WayUses(k.Id) : 0;
        bool isArea = doc.IsArea(f);
        var s = new Shape(
            f,
            System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(pts),
            pts.Length == 1 ? new Rect(pts[0], default(Size)) : Shape.Extent(pts),
            uses
        )
        {
            IsArea = isArea,
            AreaPriority = isArea ? doc.AreaPriority(f) : 0,
            HoverOnly = doc.HoverOnly(k, uses),
        };
        shapes[k] = s;
        Bin(s, true);
        if (!Buckets.TryGetValue(s.Bucket, out var bucket))
            Buckets[s.Bucket] = bucket = new();
        bucket.Add(k, s);
        dirty.Add(s.Bucket);
    }

    /// <summary>Return each shape whose bounding box touches or overlaps the world rectangle once.</summary>
    public IEnumerable<Shape> Intersecting(Rect bounds)
    {
        var grid = new Rect(
            bounds.TopLeft * MapDefaults.PickGridScale,
            bounds.Size * MapDefaults.PickGridScale
        );
        bool Matches(Shape s) =>
            s.Box.Left <= bounds.Right
            && s.Box.Right >= bounds.Left
            && s.Box.Top <= bounds.Bottom
            && s.Box.Bottom >= bounds.Top;
        if ((grid.Width / Cell.Span + 1) * (grid.Height / Cell.Span + 1) > bins.Count)
        {
            foreach (var shape in shapes.Values)
                if (Matches(shape))
                    yield return shape;
            yield break;
        }
        var seen = new HashSet<Key>();
        foreach (var cell in Cell.Over(grid))
            if (bins.TryGetValue(cell, out var bin))
                foreach (var shape in bin)
                    if (Matches(shape) && seen.Add(shape.Data.Key))
                        yield return shape;
        foreach (var shape in large)
            if (Matches(shape))
                yield return shape;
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

    /// <summary>Find a nearby node or way segment, preferring nodes. Returns null if nothing is close enough.</summary>
    /// <param name="p">World position, such as Camera.World(editor.Mouse).</param>
    /// <param name="radius">Search distance in world units, capped at 10. Divide a screen distance by Camera.Scale.</param>
    /// <param name="nodesOnly">Ignore way segments.</param>
    /// <param name="waysOnly">Ignore nodes. Leave nodesOnly false when using this option.</param>
    /// <param name="areaInset">Also pick inside areas within this world distance of an edge. Zero disables it.</param>
    public Shape? Pick(
        Point p,
        double radius,
        bool nodesOnly = false,
        bool waysOnly = false,
        double areaInset = 0
    )
    {
        radius = Math.Min(radius, 10);
        Shape? node = null;
        Shape? way = null;
        Shape? area = null;
        double areaScore = double.PositiveInfinity;
        bool areaEdge = false;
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
            double nearest = double.PositiveInfinity;
            for (int i = 1; i < s.Points.Length; i++)
            {
                var d = Shape.Closest(p, s.Points[i - 1], s.Points[i]) - p;
                var ds = d.X * d.X + d.Y * d.Y;
                nearest = Math.Min(nearest, ds);
            }
            if (!s.IsArea || areaInset <= 0)
            {
                if (nearest < bestWay)
                {
                    way = s;
                    bestWay = nearest;
                }
                return;
            }
            if (node != null || way != null || area != null && s.AreaPriority < area.AreaPriority)
                return;
            // Within one priority prefer the nearest edge, then the smallest enclosing band.
            bool edge = nearest < radius * radius;
            double score = edge ? nearest : s.Box.Width * s.Box.Height;
            if (area?.AreaPriority == s.AreaPriority && (edge == areaEdge ? score >= areaScore : areaEdge))
                return;
            if (
                !edge
                && (
                    nearest > areaInset * areaInset
                    || !s.Box.Contains(p)
                    || !Shape.Inside(p, s.Points.AsSpan())
                )
            )
                return;
            area = s;
            areaEdge = edge;
            areaScore = score;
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
        return node ?? way ?? area;
    }
}

// Packed, little-endian normalized RGBA attributes.
