using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using Avalonia;

namespace AtlasForge.Core;

/// <summary>The three kinds of OpenStreetMap objects. IDs are unique only within a kind.</summary>
public enum Kind
{
    /// <summary>A single map position, either standalone or used by a way.</summary>
    Node,

    /// <summary>An ordered list of node IDs forming a line or a closed outline.</summary>
    Way,

    /// <summary>A collection of objects with roles. AtlasForge preserves relations but does not draw them.</summary>
    Relation,
}

/// <summary>Identifies one object. A node and a way can share the same number.</summary>
/// <param name="Type">The kind of object.</param>
/// <param name="Id">Positive for server objects and negative for new local objects.</param>
public readonly record struct Key(Kind Type, long Id)
{
    /// <summary>Build a node key, for example to look up one of a way's node IDs.</summary>
    public static Key N(long id) => new(Kind.Node, id);

    /// <summary>Show the kind and ID together for messages and logs.</summary>
    public override string ToString() => $"{Type} {Id}";
}

/// <summary>One entry in a relation.</summary>
/// <param name="Ref">Key of the referenced object, which may be outside the loaded area.</param>
/// <param name="Role">How this object participates, such as outer or inner. Use an empty string for no role.</param>
public record Member(Key Ref, string Role);

/// <summary>Immutable OSM data. Use a with expression to prepare a replacement.</summary>
public sealed record Feature
{
    /// <summary>A read-only set of zero tags.</summary>
    public static readonly FrozenDictionary<string, string> Empty = FrozenDictionary<string, string>.Empty;

    /// <summary>Create a feature by copying its tags and lists. For new objects, Document.Node and Document.Way allocate IDs for you.</summary>
    /// <param name="key">Kind and ID of this object.</param>
    /// <param name="version">Server version, or zero for a new object.</param>
    /// <param name="position">Projected map position for a node. Use default for other kinds.</param>
    /// <param name="nodes">Ordered node IDs for a way. Use an empty array otherwise.</param>
    /// <param name="tags">Optional OSM key-value pairs.</param>
    /// <param name="members">Ordered entries for a relation.</param>
    /// <param name="action">Existing file action, if any. A document commit sets this automatically.</param>
    public Feature(
        Key key,
        int version,
        Point position,
        long[] nodes,
        Dictionary<string, string>? tags = null,
        Member[]? members = null,
        string? action = null
    )
    {
        Key = key;
        Version = version;
        Position = position;
        Nodes = [.. nodes];
        Tags = tags is null ? Empty : tags;
        Members = members is null ? [] : [.. members];
        Action = action;
    }

    /// <summary>Kind and ID. Use this key to look up the latest version after an edit.</summary>
    public Key Key { get; init; }

    /// <summary>OSM server version. Local edits keep the current version.</summary>
    public int Version { get; init; }

    /// <summary>Node position in projected world coordinates. Use Camera.Screen to draw it.</summary>
    public Point Position { get; init; }

    /// <summary>Ordered node IDs of a way. A closed way repeats the first ID at the end.</summary>
    public ImmutableArray<long> Nodes { get; init; }

    /// <summary>Ordered entries of a relation. Empty for nodes and ways.</summary>
    public ImmutableArray<Member> Members { get; init; }

    /// <summary>Case-sensitive OSM tags. Assign a new dictionary in a with expression to change them.</summary>
    public IReadOnlyDictionary<string, string> Tags
    {
        get;
        init => field = value.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>Export action such as create, modify or delete. Null means no queued action.</summary>
    public string? Action { get; init; }

    /// <summary>True for a way with at least four node references that starts and ends on the same node.</summary>
    public bool Closed => Nodes.Length >= 4 && Nodes[0] == Nodes[^1];

    /// <summary>Default area classification. Use Document.IsArea for plugin rules.</summary>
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

    /// <summary>Read a tag, returning an empty string if it is missing. Use Tags.ContainsKey to distinguish missing from empty.</summary>
    public string Get(string key) => Tags.GetValueOrDefault(key, "");

    /// <summary>Default display name. Use Document.Title for plugin rules.</summary>
    public string Title => Describe(Area);

    internal string Describe(bool area) =>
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
        : area ? "Area"
        : Key.Type.ToString();
}
