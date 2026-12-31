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
        var edges = new List<Vector4>();
        int vertex = 0;
        foreach (var (area, end, open) in mesh.FillRings)
        {
            if (vertex == end)
                continue;
            int start = edges.Count;
            ReadOnlySpan<ImmutableArray<Point>> contours = area is MultipartShape parts
                ? (open ? parts.Paths : parts.Rings).AsSpan()
                : [area.Points];
            AppendEdges(edges, cell.Origin, contours);

            // Only a bounded interior can be small enough to skip the distance test.
            float span =
                open || area is MultipartShape { Inverted: true }
                    ? float.MaxValue
                    : (float)Math.Min(area.Box.Width, area.Box.Height);
            for (; vertex < end; vertex++)
                vertices[vertex] = new(mesh.Fills[vertex], start, edges.Count, span, open ? 1 : 0);
        }
        for (; vertex < vertices.Length; vertex++)
            vertices[vertex] = new(mesh.Fills[vertex], 0, 0, 0, 0);
        return new(vertices, edges.ToArray());
    }

    // A block may span several contours. Only the original segments are edges,
    // never the gaps between contours or the diagonals of the tessellation.
    static void AppendEdges(List<Vector4> edges, Point origin, ReadOnlySpan<ImmutableArray<Point>> contours)
    {
        int count = 0;
        foreach (var points in contours)
            count += points.Length - 1;

        Vector2 Local(Point p) => new((float)(p.X - origin.X), (float)(p.Y - origin.Y));
        int box = -1;
        Vector2 low = default;
        Vector2 high = default;
        foreach (var points in contours)
        {
            var a = Local(points[0]);
            for (int i = 1; i < points.Length; i++)
            {
                var b = Local(points[i]);
                if (count > BlockSize)
                {
                    if (box < 0 || edges.Count - box > BlockSize)
                    {
                        box = edges.Count;
                        edges.Add(default);
                        low = high = a;
                    }
                    low = Vector2.Min(low, Vector2.Min(a, b));
                    high = Vector2.Max(high, Vector2.Max(a, b));
                    edges[box] = new(low, high.X, high.Y);
                }
                edges.Add(new(a, b.X, b.Y));
                a = b;
            }
        }
    }
}
