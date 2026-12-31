using System.Collections.Frozen;
using System.Collections.Immutable;
using Avalonia;

namespace AtlasForge.Core;

/// <summary>The three kinds of OpenStreetMap objects. IDs are unique only within a kind.</summary>
public enum Kind
{
    /// <summary>A single map position, either standalone or used by a way.</summary>
    Node,

    /// <summary>An ordered list of node IDs forming a line or a closed outline.</summary>
    Way,

    /// <summary>An ordered collection of nodes, ways or relations with member roles.</summary>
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

/// <summary>Metadata for a published OSM version. Local edits retain their source revision.</summary>
/// <param name="User">Contributor display name when available.</param>
/// <param name="Timestamp">Time this version was published.</param>
/// <param name="Changeset">OSM changeset number.</param>
/// <param name="Visible">False for a deletion in the version history.</param>
public sealed record OsmRevision(
    string? User,
    DateTimeOffset? Timestamp,
    long? Changeset,
    bool Visible = true
)
{
    /// <summary>Numeric contributor ID supplied by OSM, independent of display name.</summary>
    public long? Uid { get; init; }
}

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

    /// <summary>Published version details, if supplied by the source.</summary>
    public OsmRevision? Revision { get; init; }

    /// <summary>Node position in projected world coordinates. Use Camera.Screen to draw it.</summary>
    public Point Position
    {
        get;
        init
        {
            if (value != field)
                Source = null;
            field = value;
        }
    }

    // Only needed when projection cannot represent the input, including a deletion without coordinates.
    internal SourceCoordinates? Source { get; init; }

    /// <summary>Ordered node IDs of a way. A closed way repeats the first ID at the end.</summary>
    public ImmutableArray<long> Nodes { get; init; }

    /// <summary>Ordered entries of a relation. Empty for nodes and ways.</summary>
    public ImmutableArray<Member> Members { get; init; }

    /// <summary>Case-sensitive OSM tags. Assign a new dictionary in a with expression to change them.</summary>
    public IReadOnlyDictionary<string, string> Tags
    {
        get;
        init => field = Freeze(value);
    }

    // Imports often repeat the same single tag on consecutive ways. Keep at most
    // one small immutable snapshot per reader thread, never the caller's dictionary.
    [ThreadStatic]
    static FrozenDictionary<string, string>? lastTag;

    static FrozenDictionary<string, string> Freeze(IReadOnlyDictionary<string, string> tags)
    {
        if (tags is not Dictionary<string, string> { Count: 1 } single)
            return tags.ToFrozenDictionary(StringComparer.Ordinal);

        // Use the concrete dictionary enumerator to avoid boxing on every feature.
        using var iterator = single.GetEnumerator();
        iterator.MoveNext();
        var (key, value) = iterator.Current;
        if (key.Length > Osm.MaxTagLength || value is not { Length: <= Osm.MaxTagLength })
            return single.ToFrozenDictionary(StringComparer.Ordinal);
        if (lastTag != null && lastTag.TryGetValue(key, out var prior) && prior == value)
            return lastTag;
        return lastTag = single.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>Export action such as create, modify or delete. Null means no queued action.</summary>
    public string? Action { get; init; }

    /// <summary>True for a way with at least four node references that starts and ends on the same node.</summary>
    public bool Closed => Nodes.Length >= 4 && Nodes[0] == Nodes[^1];

    /// <summary>Read a tag, returning an empty string if it is missing. Use Tags.ContainsKey to distinguish missing from empty.</summary>
    public string Get(string key) => Tags.GetValueOrDefault(key, "");
}
