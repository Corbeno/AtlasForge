using Avalonia;

namespace AtlasForge.Core;

public static partial class Osm
{
    static Kind? ElementKind(string type) =>
        type switch
        {
            "node" => Kind.Node,
            "way" => Kind.Way,
            "relation" => Kind.Relation,
            _ => null,
        };

    internal static Kind ParseKind(string type) =>
        ElementKind(type) ?? throw new InvalidDataException($"Unsupported OSM element type: {type}");

    internal static Point NodePosition(double lat, double lon)
    {
        if (!(Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180))
            throw new InvalidDataException("Invalid node coordinates");
        return Mercator.Project(lat, lon);
    }
}
