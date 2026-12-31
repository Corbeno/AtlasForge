using System.Collections.Immutable;
using System.Numerics;
using Avalonia;

namespace AtlasForge;

// Cell workers prepare the upload data. A with-expression can change the mesh
// arrays, so a copy drops the buffers and follows the plain Mesh upload path.
internal sealed record PreparedMesh : Mesh
{
    internal NodeIcon[] Icons { get; init; } = [];
    internal FillBuffers? Buffers { get; }

    private PreparedMesh(PreparedMesh source)
        : base(source) => Icons = source.Icons;

    internal PreparedMesh(Cell cell, Mesh source)
        : base(source) => Buffers = FillBuffers.Build(cell, source);
}

internal readonly record struct FillVertex(Fill Fill, float Start, float End, float Span, float OpenPath);

internal readonly record struct FillBuffers(FillVertex[] Vertices, Vector4[] Edges)
{
    const int BlockSize = 16; // Matches readEdge and bandCoverage in fill.frag.

    internal static FillBuffers Build(Cell cell, Mesh mesh)
    {
        var vertices = new FillVertex[mesh.Fills.Length];
        var edges = new Vector4[EdgeCapacity(mesh)];
        int next = 0;
        int vertex = 0;
        foreach (var (area, end, open) in mesh.FillRings)
        {
            if (vertex == end)
                continue;
            int start = next;
            next += WriteEdges(edges.AsSpan(start), cell.Origin, area, open);

            // Only a bounded interior can be small enough to skip the distance test.
            float span =
                open || area is MultipartShape { Inverted: true }
                    ? float.MaxValue
                    : (float)Math.Min(area.Box.Width, area.Box.Height);
            for (; vertex < end; vertex++)
                vertices[vertex] = new(mesh.Fills[vertex], start, next, span, open ? 1 : 0);
        }
        for (; vertex < vertices.Length; vertex++)
            vertices[vertex] = new(mesh.Fills[vertex], 0, 0, 0, 0);
        return new(vertices, edges);
    }

    static int EdgeCapacity(Mesh mesh)
    {
        int slots = 0;
        int previous = 0;
        foreach (var (area, end, open) in mesh.FillRings)
        {
            if (previous != end)
                slots += Storage(SegmentCount(area, open));
            previous = end;
        }
        return slots;
    }

    // A full binary tree has one fewer branch than leaves. Each node occupies
    // two texels. Small contours need only the segment data.
    static int Storage(int count)
    {
        int leaves = (count + BlockSize - 1) / BlockSize;
        return leaves <= 1 ? count : count + 2 * (2 * leaves - 1);
    }

    static int SegmentCount(Shape area, bool open)
    {
        if (area is not MultipartShape parts)
            return area.Points.Length - 1;
        int count = 0;
        foreach (var points in open ? parts.Paths : parts.Rings)
            count += points.Length - 1;
        return count;
    }

    static int WriteEdges(Span<Vector4> target, Point origin, Shape area, bool open)
    {
        ReadOnlySpan<ImmutableArray<Point>> contours = area is MultipartShape parts
            ? (open ? parts.Paths : parts.Rings).AsSpan()
            : [area.Points];
        int count = SegmentCount(area, open);
        int length = Storage(count);
        // Write the raw edges at the end. Emitting headers in preorder moves
        // segments left, never overwriting any unread input.
        var segments = target.Slice(length - count, count);
        int next = 0;
        Vector2 Local(Point p) => new((float)(p.X - origin.X), (float)(p.Y - origin.Y));
        foreach (var points in contours)
        {
            var a = Local(points[0]);
            for (int i = 1; i < points.Length; i++)
            {
                var b = Local(points[i]);
                segments[next++] = new(a, b.X, b.Y);
                a = b;
            }
        }
        if (count > BlockSize)
            WriteTree(target, segments, !open && contours.Length > 1);
        return length;
    }

    // A miss in fill.frag jumps past the entire subtree. A hit enters its
    // children or reads the leaf's segments. Open paths keep their join order.
    static int WriteTree(Span<Vector4> target, Span<Vector4> segments, bool partition)
    {
        var low = new Vector2(float.PositiveInfinity);
        var high = new Vector2(float.NegativeInfinity);
        foreach (var edge in segments)
        {
            var a = new Vector2(edge.X, edge.Y);
            var b = new Vector2(edge.Z, edge.W);
            low = Vector2.Min(low, Vector2.Min(a, b));
            high = Vector2.Max(high, Vector2.Max(a, b));
        }
        target[0] = new(low, high.X, high.Y);
        int count = segments.Length;
        if (count <= BlockSize)
        {
            target[1] = new(count, count, 0, 0);
            segments.CopyTo(target[2..]);
            return 2 + count;
        }
        // Disjoint islands can arrive in arbitrary order. A single ring is
        // already spatially coherent and needs no sorting.
        if (partition)
        {
            if (high.X - low.X > high.Y - low.Y)
                segments.Sort(static (a, b) => (a.X + a.Z).CompareTo(b.X + b.Z));
            else
                segments.Sort(static (a, b) => (a.Y + a.W).CompareTo(b.Y + b.W));
        }
        int leaves = (count + BlockSize - 1) / BlockSize;
        int split = (leaves / 2) * BlockSize;
        int left = WriteTree(target[2..], segments[..split], partition);
        int right = WriteTree(target[(2 + left)..], segments[split..], partition);
        target[1] = new(left + right, 0, 0, 0);
        return 2 + left + right;
    }
}
