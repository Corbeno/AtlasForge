using Avalonia;

namespace AtlasForge.Core;

public static partial class Osm
{
    /// <summary>Determine outer and inner roles for separate or nested multipolygon rings in input order.</summary>
    /// <param name="rings">Closed rings in projected coordinates. Repeat the first point at the end.</param>
    /// <exception cref="InvalidOperationException">Two rings touch or cross.</exception>
    public static string[] MultipolygonRoles(IReadOnlyList<Point[]> rings)
    {
        if (rings.Any(r => r.Length < 4 || r[0] != r[^1]))
            throw new ArgumentException("Expected closed multipolygon rings.", nameof(rings));
        var bounds = rings.Select(r => Shape.Extent(r)).ToArray();
        var depth = new int[rings.Count];
        for (int i = 0; i < rings.Count; i++)
        for (int j = 0; j < i; j++)
        {
            if (!bounds[i].Inflate(1e-8).Intersects(bounds[j]))
                continue;
            var a = rings[i];
            var b = rings[j];
            for (int k = 1; k < a.Length; k++)
            for (int l = 1; l < b.Length; l++)
                if (Crosses(a[k - 1], a[k], b[l - 1], b[l]))
                    throw new InvalidOperationException("Multipolygon boundaries must not touch or cross.");
            if (Shape.Inside(a[0], b))
                depth[i]++;
            if (Shape.Inside(b[0], a))
                depth[j]++;
        }
        return depth.Select(d => d % 2 == 0 ? "outer" : "inner").ToArray();
    }

    static bool Crosses(Point a, Point b, Point c, Point d)
    {
        static double Side(Point x, Point y, Point z) =>
            (y.X - x.X) * (z.Y - x.Y) - (y.Y - x.Y) * (z.X - x.X);
        return new Rect(a, b).Normalize().Inflate(1e-8).Intersects(new Rect(c, d).Normalize().Inflate(1e-8))
            && Side(a, b, c) * Side(a, b, d) <= 0
            && Side(c, d, a) * Side(c, d, b) <= 0;
    }
}
