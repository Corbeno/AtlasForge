using System.Collections.Immutable;
using Avalonia;

namespace AtlasForge.Core;

/// <summary>Each shape belongs to the cell containing the center of its bounding box.</summary>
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

/// <summary>Geometry for drawing and picking. Look it up again after edits.</summary>
/// <param name="Data">Feature at the time the shape was built.</param>
/// <param name="Points">Projected positions in drawing order.</param>
/// <param name="Box">Bounding rectangle in world coordinates.</param>
/// <param name="WayUses">Number of visits to this node by loaded ways, excluding ring closure.</param>
public record Shape(Feature Data, ImmutableArray<Point> Points, Rect Box, int WayUses = 0)
{
    /// <summary>Includes repeated nodes within one way. Document.IsJunction requires distinct ways.</summary>
    public bool Shared => WayUses > 1;

    /// <summary>True for ordinary vertices and nodes shared only by distinct area boundaries.</summary>
    public bool HoverOnly { get; internal init; } = WayUses == 1;

    /// <summary>Test a point against a ring. Repeat the first point at the end.</summary>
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

    internal static double DistanceSquared(Point p, ImmutableArray<Point> points)
    {
        double nearest = double.PositiveInfinity;
        for (int i = 1; i < points.Length; i++)
        {
            var d = Closest(p, points[i - 1], points[i]) - p;
            nearest = Math.Min(nearest, d.X * d.X + d.Y * d.Y);
        }
        return nearest;
    }

    // Keep squared distances so picking needs no square root. Defer the parity
    // test until after the cheaper priority and edge comparisons.
    internal readonly record struct BoundaryHit(
        double Closed,
        double Open = double.PositiveInfinity,
        bool OnAreaSide = false
    )
    {
        public double Nearest => Math.Min(Closed, Open);

        public bool InBand(Shape shape, Point p, double insetSquared) =>
            (OnAreaSide && Open <= insetSquared) || (Closed <= insetSquared && shape.Contains(p));
    }

    internal virtual BoundaryHit Measure(Point p) => new(DistanceSquared(p, Points));

    internal virtual bool Contains(Point p) => Box.Contains(p) && Inside(p, Points.AsSpan());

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
        // Preserve exact endpoints so adjacent segments agree at a shared vertex.
        return t <= 0 ? a
            : t >= 1 ? b
            : a + d * t;
    }
}

/// <summary>Immutable geometry with closed contours and independent open paths.
/// Points holds the first contour or path for styles that only need one.</summary>
public sealed record MultipartShape : Shape
{
    /// <summary>Closed contours using even-odd parity. Repeat the first point at the end.</summary>
    public ImmutableArray<ImmutableArray<Point>> Rings { get; }

    /// <summary>Paths with no closing segment. Area bands follow the right side in screen coordinates.</summary>
    public ImmutableArray<ImmutableArray<Point>> Paths { get; }

    /// <summary>Draw the exterior side of the rings, for example when only holes have loaded.</summary>
    public bool Inverted { get; }

    /// <summary>Copy the projected geometry. Supply at least one ring or path and set IsArea for fills.</summary>
    public MultipartShape(Feature data, Point[][] rings, Point[][] paths, bool inverted = false)
        : this(
            data,
            rings.Select(r => r.ToImmutableArray()).ToImmutableArray(),
            paths.Select(r => r.ToImmutableArray()).ToImmutableArray(),
            inverted
        ) { }

    MultipartShape(
        Feature data,
        ImmutableArray<ImmutableArray<Point>> rings,
        ImmutableArray<ImmutableArray<Point>> paths,
        bool inverted
    )
        : base(
            data,
            rings.Length > 0 ? rings[0]
                : paths.Length > 0 ? paths[0]
                : throw new ArgumentException("Supply a ring or path."),
            Extent(rings.Concat(paths).SelectMany(p => p))
        )
    {
        if (rings.Any(r => r.Length < 4 || r[0] != r[^1]) || paths.Any(p => p.Length < 2))
            throw new ArgumentException("Close each ring and supply at least two points per path.");
        Rings = rings;
        Paths = paths;
        Inverted = inverted;
    }

    internal override BoundaryHit Measure(Point p)
    {
        double closed = double.PositiveInfinity;
        double open = double.PositiveInfinity;
        foreach (var ring in Rings)
            closed = Math.Min(closed, DistanceSquared(p, ring));
        // Match fill.frag. At a shared closest vertex the turn determines
        // the side of the entire join, independently of the first edge's normal.
        bool onAreaSide = false;
        foreach (var path in Paths)
        {
            Point? incoming = null;
            for (int i = 1; i < path.Length; i++)
            {
                var a = path[i - 1];
                var b = path[i];
                if (a == b)
                    continue;
                var segment = b - a;
                var closest = Closest(p, a, b);
                var previous = incoming;
                incoming = null;
                if (previous is { } arriving && closest == a)
                {
                    onAreaSide = arriving.X * segment.Y < arriving.Y * segment.X;
                    continue;
                }
                var offset = p - closest;
                var distance = offset.X * offset.X + offset.Y * offset.Y;
                if (distance >= open)
                    continue;
                open = distance;
                if (closest == b)
                    incoming = segment;
                var delta = p - a;
                onAreaSide = segment.X * delta.Y >= segment.Y * delta.X;
            }
        }
        return new(closed, open, onAreaSide);
    }

    internal override bool Contains(Point p)
    {
        var inside = Inverted;
        foreach (var ring in Rings)
            inside ^= Inside(p, ring.AsSpan());
        return inside;
    }
}

/// <summary>Geometry lookup for the loaded map. Use Document.Index to query the current document.</summary>
public class SpatialIndex
{
    readonly Dictionary<Key, Shape> shapes = new();

    internal void ReserveShapes(int capacity) => shapes.EnsureCapacity(capacity);

    readonly Dictionary<Key, Shape> relations = new();

    /// <summary>Derived shapes for rendering and picking. Editing and snapping still use the original members.</summary>
    public IReadOnlyDictionary<Key, Shape> RelationShapes { get; }

    /// <summary>Includes all nodes and only ways with at least two references and no missing nodes.</summary>
    public IReadOnlyDictionary<Key, Shape> Shapes { get; }

    /// <summary>Create an empty index. Each document maintains its own index.</summary>
    public SpatialIndex()
    {
        Shapes = shapes.AsReadOnly();
        RelationShapes = relations.AsReadOnly();
        Dirty = dirty.AsReadOnly();
    }

    // Update removes the exact snapshot before adding its replacement. Both cell
    // indexes can store that reference without copying keys or hashing geometry.
    readonly Dictionary<Cell, HashSet<Shape>> Buckets = new();
    readonly HashSet<Cell> dirty = new();

    /// <summary>Cells currently holding shapes.</summary>
    public IEnumerable<Cell> Cells => Buckets.Keys;

    /// <summary>Cells awaiting a mesh rebuild. Inspect this set without clearing it.</summary>
    public IReadOnlySet<Cell> Dirty { get; }

    readonly Dictionary<Key, int> hidden = new();

    /// <summary>True while any plugin hides this feature from map meshes. Picking is unchanged.</summary>
    public bool IsHidden(Key key) => hidden.ContainsKey(key);

    /// <summary>Hide shapes from drawing until disposed. They remain selectable.</summary>
    /// <remarks>Include dependent ways and relations explicitly. Rebuild after hiding and restoring.</remarks>
    public IDisposable HideShapes(IEnumerable<Key> keys)
    {
        var scope = new VisibilityScope(this, keys.Distinct().ToArray());
        scope.Hide();
        return scope;
    }

    sealed class VisibilityScope(SpatialIndex index, Key[] keys) : IDisposable
    {
        bool active;

        public void Hide() => Set(true);

        public void Dispose() => Set(false);

        void Set(bool hide)
        {
            if (active == hide)
                return;
            active = hide;
            foreach (var key in keys)
            {
                int count = index.hidden.GetValueOrDefault(key) + (hide ? 1 : -1);
                if (count == 0)
                    index.hidden.Remove(key);
                else
                    index.hidden[key] = count;
                if (count != (hide ? 1 : 0))
                    continue;
                var source = key.Type == Kind.Relation ? index.relations : index.shapes;
                if (source.TryGetValue(key, out var shape))
                    index.dirty.Add(shape.Bucket);
            }
        }
    }

    /// <summary>Check for visible geometry without allocating a cell snapshot.</summary>
    public bool HasVisibleShapes(Cell cell) =>
        Buckets.TryGetValue(cell, out var bucket)
        && bucket.Count > 0
        && (hidden.Count == 0 || bucket.Any(shape => !IsHidden(shape.Data.Key)));

    /// <summary>Copy visible shapes assigned to this cell by their centers. Shapes can extend outside the cell.</summary>
    public Shape[] CellShapes(Cell cell) =>
        !Buckets.TryGetValue(cell, out var bucket) ? []
        : hidden.Count == 0 ? bucket.ToArray()
        : bucket.Where(s => !IsHidden(s.Data.Key)).ToArray();

    /// <summary>Mark every occupied cell for rebuilding, for example after changing mesh style.</summary>
    public void InvalidateAll() => dirty.UnionWith(Buckets.Keys);

    /// <summary>Return and clear pending mesh updates. Use Dirty to inspect them without clearing.</summary>
    public Cell[] TakeDirty()
    {
        var cells = dirty.ToArray();
        dirty.Clear();
        return cells;
    }

    // Index the full bounds so long ways can be picked far from their center cell.
    readonly Dictionary<Cell, HashSet<Shape>> bins = new();
    readonly HashSet<Shape> large = new(ReferenceEqualityComparer.Instance);

    void Bin(Shape s, bool add)
    {
        var rect = Grid(s.Box);
        if ((rect.Width / Cell.Span + 1) * (rect.Height / Cell.Span + 1) > MapDefaults.MaxPickCells)
        {
            if (add)
                large.Add(s);
            else
                large.Remove(s);
            return;
        }
        var first = Cell.At(rect.TopLeft);
        var last = Cell.At(rect.BottomRight);
        for (int y = first.Y; y <= last.Y; y++)
        for (int x = first.X; x <= last.X; x++)
        {
            var c = new Cell(x, y);
            if (add)
            {
                if (!bins.TryGetValue(c, out var bin))
                    bins[c] = bin = new(ReferenceEqualityComparer.Instance);
                bin.Add(s);
            }
            else if (bins.TryGetValue(c, out var bin) && bin.Remove(s) && bin.Count == 0)
                bins.Remove(c);
        }
    }

    // A rule change can alter paint and picking, but never moves a way or vertex.
    // Keep the geometry shared with any snapshots still in use by mesh workers.
    internal void Reclassify(Key key, Document doc)
    {
        if (!shapes.TryGetValue(key, out var old))
            return;
        bool area = doc.IsArea(old.Data);
        int priority = area ? doc.AreaPriority(old.Data) : 0;
        bool hoverOnly = doc.HoverOnly(key, old.WayUses);
        if (area == old.IsArea && priority == old.AreaPriority && hoverOnly == old.HoverOnly)
            return;
        Remove(old);
        Add(old with { IsArea = area, AreaPriority = priority, HoverOnly = hoverOnly }, shapes);
    }

    void Remove(Shape old)
    {
        Bin(old, false);
        dirty.Add(old.Bucket);
        var group = Buckets[old.Bucket];
        group.Remove(old);
        if (group.Count == 0)
            Buckets.Remove(old.Bucket);
    }

    internal void Update(Key k, Document doc)
    {
        var target = k.Type == Kind.Relation ? relations : shapes;
        if (target.Remove(k, out var old))
            Remove(old);
        if (doc.Find(k) is not { } f)
            return;
        if (k.Type == Kind.Relation)
        {
            if (doc.RelationShape(f) is { } geometry)
                Add(geometry with { Data = f, AreaPriority = doc.AreaPriority(f) }, target);
            return;
        }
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
        Add(s, target);
    }

    void Add(Shape s, Dictionary<Key, Shape> target)
    {
        var k = s.Data.Key;
        target[k] = s;
        Bin(s, true);
        if (!Buckets.TryGetValue(s.Bucket, out var bucket))
            Buckets[s.Bucket] = bucket = new(ReferenceEqualityComparer.Instance);
        bucket.Add(s);
        dirty.Add(s.Bucket);
    }

    static Rect Grid(Rect bounds) =>
        new(bounds.TopLeft * MapDefaults.PickGridScale, bounds.Size * MapDefaults.PickGridScale);

    // Visit a shape once, in the first bin shared by its bounds and the query.
    // Very wide queries are cheaper to scan directly and cannot overflow Cell.Over.
    IEnumerable<Shape> Candidates(Rect bounds, bool includeRelations)
    {
        var grid = Grid(bounds);
        if ((grid.Width / Cell.Span + 1) * (grid.Height / Cell.Span + 1) > bins.Count)
        {
            foreach (var shape in shapes.Values)
                yield return shape;
            if (includeRelations)
                foreach (var shape in relations.Values)
                    yield return shape;
            yield break;
        }
        var first = Cell.At(grid.TopLeft);
        foreach (var cell in Cell.Over(grid))
        {
            if (!bins.TryGetValue(cell, out var bin))
                continue;
            foreach (var shape in bin)
            {
                if (!includeRelations && shape.Data.Key.Type == Kind.Relation)
                    continue;
                if (shape.Data.Key.Type != Kind.Node)
                {
                    var start = Cell.At(shape.Box.TopLeft * MapDefaults.PickGridScale);
                    if (cell.X != Math.Max(first.X, start.X) || cell.Y != Math.Max(first.Y, start.Y))
                        continue;
                }
                yield return shape;
            }
        }
        foreach (var shape in large)
            if (includeRelations || shape.Data.Key.Type != Kind.Relation)
                yield return shape;
    }

    /// <summary>Return each node or way whose bounding box touches or overlaps the world rectangle once.</summary>
    public IEnumerable<Shape> Intersecting(Rect bounds)
    {
        foreach (var shape in Candidates(bounds, includeRelations: false))
            if (
                shape.Box.Left <= bounds.Right
                && shape.Box.Right >= bounds.Left
                && shape.Box.Top <= bounds.Bottom
                && shape.Box.Bottom >= bounds.Top
            )
                yield return shape;
    }

    /// <summary>Find nodes and ways entirely inside a selection rectangle in world coordinates.</summary>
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
                foreach (var shape in group)
                    if (shape.Data.Key.Type != Kind.Relation && bounds.Contains(shape.Box))
                        yield return shape.Data;
    }

    /// <summary>Find a nearby node, way or indexed relation, preferring nodes. Returns null if nothing is close enough.</summary>
    /// <param name="p">World position, such as Camera.World(editor.Mouse).</param>
    /// <param name="radius">Search distance in world units, capped at 10. Divide a screen distance by Camera.Scale.</param>
    /// <param name="nodesOnly">Skip ways and relations.</param>
    /// <param name="waysOnly">Only target ways, including individual relation members.</param>
    /// <param name="areaInset">Inset in world units. Zero selects edges only. Infinity includes the whole area.</param>
    public Shape? Pick(
        Point p,
        double radius,
        bool nodesOnly = false,
        bool waysOnly = false,
        double areaInset = 0
    )
    {
        radius = Math.Min(radius, 10);
        var search = nodesOnly || waysOnly || relations.Count == 0 ? radius : Math.Max(radius, areaInset);
        Shape? node = null;
        Shape? memberBoundary = null;
        double boundaryDistance = radius * radius;
        Shape? way = null;
        Shape? area = null;
        (int Priority, bool Edge, double Score) areaRank = default;
        double bestNode = radius * radius;
        double bestWay = bestNode;
        var bounds = new Rect(p, default(Size)).Inflate(search);
        foreach (var s in Candidates(bounds, includeRelations: !nodesOnly && !waysOnly))
        {
            if (waysOnly && s.Data.Key.Type != Kind.Way)
                continue;
            if (!s.Box.Inflate(s is MultipartShape ? search : radius).Contains(p))
                continue;
            if (s.Data.Key.Type == Kind.Node)
            {
                var d = s.Points[0] - p;
                var ds = d.X * d.X + d.Y * d.Y;
                if (ds < bestNode)
                {
                    node = s;
                    bestNode = ds;
                }
                continue;
            }
            if (nodesOnly || node != null)
                continue;
            var hit = s.Measure(p);
            var nearest = hit.Nearest;
            if (!s.IsArea || areaInset <= 0)
            {
                if (nearest < bestWay || (way != null && nearest == bestWay && Prefer(s, way)))
                {
                    way = s;
                    bestWay = nearest;
                }
                continue;
            }
            bool edge = nearest < radius * radius;
            // A member outline should not bypass the area priority of its parent.
            if (edge && s.Data.Key.Type == Kind.Relation && nearest < boundaryDistance)
            {
                memberBoundary = s;
                boundaryDistance = nearest;
            }
            // At equal priority, prefer edges, then the nearest edge or smallest bounding box.
            var rank = (s.AreaPriority, edge, edge ? -nearest : -s.Box.Width * s.Box.Height);
            int order = rank.CompareTo(areaRank);
            if (area != null && (order < 0 || order == 0 && !Prefer(s, area)))
                continue;
            if (!edge && !hit.InBand(s, p, areaInset * areaInset))
                continue;
            area = s;
            areaRank = rank;
        }

        static bool Prefer(Shape candidate, Shape other) =>
            candidate.Data.Key.Type == Kind.Relation
            && (
                other.Data.Key.Type != Kind.Relation
                || candidate.Box.Width * candidate.Box.Height < other.Box.Width * other.Box.Height
            );
        // Let the parent area compete for a hit on its boundary instead of losing to its own member way.
        if (
            way != null
            && memberBoundary != null
            && memberBoundary.Data.Members.Any(m => m.Ref == way.Data.Key)
        )
            way = null;
        return node ?? way ?? area;
    }
}
