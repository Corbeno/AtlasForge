using Avalonia;

namespace AtlasForge.Core;

public static partial class Osm
{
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
