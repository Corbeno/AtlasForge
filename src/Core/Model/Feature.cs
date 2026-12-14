using System.Globalization;
using Avalonia;

namespace AtlasForge.Core;

public enum Kind
{
    Node,
    Way,
    Relation,
}

public readonly record struct Key(Kind Type, long Id)
{
    public static Key N(long id) => new(Kind.Node, id);

    public override string ToString() => $"{Type} {Id}";
}

public record Member(Key Ref, string Role);

public record Feature(
    Key Key,
    int Version,
    Point Position,
    long[] Nodes,
    Dictionary<string, string> Tags,
    Member[]? Members = null,
    string? Action = null
)
{
    public static readonly Dictionary<string, string> Empty = new();
    public bool Closed => Nodes.Length >= 4 && Nodes[0] == Nodes[^1];
    public bool Area =>
        Closed
        && Get("area") != "no"
        && (
            Get("area") == "yes"
            || !Tags.Keys.Any(k =>
                k is "highway" or "barrier" or "railway" or "waterway" or "route" or "power" or "boundary"
            )
                && Get("natural") != "coastline"
        );

    public string Get(string key) => Tags.GetValueOrDefault(key, "");

    public string Title =>
        Get("name") is { Length: > 0 } name ? name
        : new[]
        {
            "amenity",
            "shop",
            "building",
            "highway",
            "leisure",
            "landuse",
            "natural",
            "railway",
            "tourism",
            "barrier",
        }.FirstOrDefault(Tags.ContainsKey)
            is string k
            ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(
                (Get(k) == "yes" ? k : Get(k)).Replace('_', ' ')
            )
        : Area ? "Area"
        : Key.Type.ToString();
}
