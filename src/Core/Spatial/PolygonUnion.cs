using Avalonia;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Overlay.Snap;
using NetTopologySuite.Simplify;
using Point = Avalonia.Point;

namespace AtlasForge.Core;

/// <summary>Combine projected outlines that overlap or share a wall and form one simple ring.</summary>
public static class PolygonUnion
{
    // A projected endpoint on a sloping wall can be a few floating-point units off.
    const double Tolerance = 1e-8;

    static Polygon Ring(IEnumerable<Point> points)
    {
        var coords = points.Select(p => new Coordinate(p.X, p.Y)).ToList();
        if (!coords[0].Equals2D(coords[^1]))
            coords.Add(coords[0]);
        return new Polygon(new LinearRing(coords.ToArray()));
    }

    /// <summary>Return an open list of boundary vertices and the keys consumed. Null means the union requires more than one ring or has invalid geometry.</summary>
    public static Point[]? Join(
        IReadOnlyList<Point> outline,
        IEnumerable<Shape> candidates,
        out List<Key> joined
    )
    {
        joined = [];
        if (outline.Count < 3 || outline.Count == 3 && outline[0] == outline[^1])
            return null;
        try
        {
            var input = Ring(outline);
            if (!input.IsValid)
                return null;
            NetTopologySuite.Geometries.Geometry union = input;
            foreach (var shape in candidates)
            {
                if (shape.Points.Length < 4)
                    continue;
                var part = Ring(shape.Points);
                if (!part.IsValid)
                    continue;
                var pair = GeometrySnapper.Snap(input, part, Tolerance);
                var relation = pair[0].Relate(pair[1]);
                if (!relation.Matches("2********") && !relation.Matches("****1****"))
                    continue;
                var aligned = joined.Count == 0 ? pair : GeometrySnapper.Snap(union, part, Tolerance);
                union = aligned[0].Union(aligned[1]);
                joined.Add(shape.Data.Key);
            }
            if (joined.Count == 0)
                return outline.ToArray();
            if (union is not Polygon { NumInteriorRings: 0 } polygon || !polygon.IsValid)
                return null;
            var simplified = DouglasPeuckerSimplifier.Simplify(polygon, Tolerance);
            if (simplified is not Polygon { NumInteriorRings: 0, IsEmpty: false, IsValid: true } result)
                return null;
            return result.ExteriorRing.Coordinates.SkipLast(1).Select(c => new Point(c.X, c.Y)).ToArray();
        }
        catch (TopologyException)
        {
            return null;
        }
    }
}
