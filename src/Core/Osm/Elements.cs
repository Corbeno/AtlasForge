using Avalonia;

namespace AtlasForge.Core;

internal sealed record SourceCoordinates(double? Latitude, double? Longitude);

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

    internal static (Point Position, SourceCoordinates? Source) NodePosition(
        double? latitude,
        double? longitude,
        bool deleted
    )
    {
        if (deleted && latitude == null && longitude == null)
            return (default, new(null, null));
        if (latitude is not double lat || longitude is not double lon)
            throw new InvalidDataException("Missing node coordinates");
        if (!(Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180))
            throw new InvalidDataException("Invalid node coordinates");
        return (Mercator.Project(lat, lon), Math.Abs(lat) > MapDefaults.LatitudeLimit ? new(lat, lon) : null);
    }
}
