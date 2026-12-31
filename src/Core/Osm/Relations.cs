using Avalonia;

namespace AtlasForge.Core;

public static partial class Osm
{
    /// <summary>Return a multipolygon with roles inferred from its closed member ways. Returns null for incomplete or inconsistent rings.</summary>
    public static Feature? InferMultipolygonRoles(Document doc, Feature relation)
    {
        if (relation.Get("type") != "multipolygon" || relation.Members.Length == 0)
            return null;
        var rings = new Point[relation.Members.Length][];
        for (var i = 0; i < rings.Length; i++)
        {
            if (
                !doc.Index.Shapes.TryGetValue(relation.Members[i].Ref, out var shape)
                || !shape.Data.Closed
                || shape.Points.Length < 4
            )
                return null;
            rings[i] = shape.Points.ToArray();
        }
        if (RingRoles(rings) is not { } roles)
            return null;
        return relation with { Members = [.. relation.Members.Select((m, i) => m with { Role = roles[i] })] };
    }

    /// <summary>Determine outer and inner roles for separate or nested multipolygon rings in input order.</summary>
    /// <param name="rings">Closed rings in projected coordinates. Repeat the first point at the end.</param>
    /// <exception cref="InvalidOperationException">A ring is invalid or two rings overlap or share an edge. Isolated point contacts are allowed.</exception>
    public static string[] MultipolygonRoles(IReadOnlyList<Point[]> rings)
    {
        if (rings.Any(r => r.Length < 4 || r[0] != r[^1]))
            throw new ArgumentException("Expected closed multipolygon rings.", nameof(rings));
        return RingRoles(rings)
            ?? throw new InvalidOperationException("Expected valid, separate multipolygon boundaries.");
    }
}
