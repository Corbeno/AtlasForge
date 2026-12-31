using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;

namespace AtlasForge.Core;

/// <summary>Root of an OSM JSON response.</summary>
/// <param name="Elements">Objects returned by the map server.</param>
internal sealed record MapResponse(ApiElement[] Elements);

/// <summary>One relation entry in an OSM JSON response.</summary>
/// <param name="Type">Object type, such as way.</param>
/// <param name="Ref">Numeric ID of the referenced object.</param>
/// <param name="Role">How the object participates in the relation.</param>
internal sealed record ApiMember(string Type, long Ref, string Role);

/// <summary>OSM object as returned by the JSON API. Call Convert to project node coordinates.</summary>
/// <param name="Type">node, way or relation.</param>
/// <param name="Id">OSM object number.</param>
/// <param name="Version">Server version.</param>
/// <param name="Lat">Node latitude in degrees.</param>
/// <param name="Lon">Node longitude in degrees.</param>
/// <param name="Nodes">Ordered node IDs for ways.</param>
/// <param name="Tags">Optional key-value pairs.</param>
/// <param name="Members">Ordered references for relations.</param>
/// <param name="User">Contributor display name.</param>
/// <param name="Uid">Contributor ID.</param>
/// <param name="Timestamp">Publication time.</param>
/// <param name="Changeset">Changeset number.</param>
/// <param name="Visible">False for a deleted version.</param>
internal sealed record ApiElement(
    string Type,
    long Id,
    int Version,
    double? Lat,
    double? Lon,
    long[]? Nodes,
    Dictionary<string, string>? Tags,
    ApiMember[]? Members,
    string? User,
    long? Uid,
    DateTimeOffset? Timestamp,
    long? Changeset,
    bool? Visible
)
{
    /// <summary>Build an immutable feature. Throws InvalidDataException for an unknown object type.</summary>
    public Feature Convert()
    {
        var kind = Osm.ParseKind(Type);
        var node = kind == Kind.Node ? Osm.NodePosition(Lat, Lon, Visible == false) : default;
        return new(
            new(kind, Id),
            Version,
            node.Position,
            Nodes ?? [],
            Tags,
            Members?.Select(m => new Member(new(Osm.ParseKind(m.Type), m.Ref), m.Role)).ToArray()
        )
        {
            Revision = Osm.Revision(User, Uid, Timestamp, Changeset, Visible ?? true),
            Source = node.Source,
        };
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(MapResponse))]
partial class MapJson : JsonSerializerContext { }

public static partial class Osm
{
    /// <summary>Format a world rectangle as west, south, east and north in degrees for an OSM request.</summary>
    public static string FormatBounds(Rect r) =>
        FormattableString.Invariant(
            $"{Mercator.Lon(r.Left):F8},{Mercator.Lat(r.Bottom):F8},{Mercator.Lon(r.Right):F8},{Mercator.Lat(r.Top):F8}"
        );

    /// <summary>Convert an OSM JSON response stream to projected features. Use Osm.Read for XML.</summary>
    public static List<Feature> ReadJson(Stream stream)
    {
        var elements = JsonSerializer.Deserialize(stream, MapJson.Default.MapResponse)?.Elements
            ?? throw new InvalidDataException("Missing OSM elements");
        var list = new List<Feature>(elements.Length);
        foreach (var element in elements)
            list.Add(element.Convert());
        return list;
    }
}
