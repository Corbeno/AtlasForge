using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;

namespace AtlasForge.Core;

internal sealed record MapResponse(ApiElement[] Elements);

internal sealed record ApiMember(string Type, long Ref, string Role);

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

    /// <summary>Read OSM JSON in response order, keeping all versions in history responses.</summary>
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
