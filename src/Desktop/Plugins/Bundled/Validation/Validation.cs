using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Valid;
using static AtlasForge.Core.Osm;

namespace AtlasForge;

internal sealed partial class OsmValidator
{
    /// <summary>Check a live feature against the loaded map or an immutable snapshot.</summary>
    /// <param name="feature">The object to check.</param>
    /// <param name="items">Live objects indexed by key, excluding deletions.</param>
    /// <param name="referenced">Whether another loaded object uses this feature.</param>
    public static IEnumerable<OsmIssue> Validate(
        Feature feature,
        IReadOnlyDictionary<Key, Feature> items,
        bool referenced
    )
    {
        var key = feature.Key;
        if (key.Id == 0)
            yield return new(key, "Invalid IDs", "An object cannot have ID zero.", true);
        if (!referenced && feature.Tags.Count == 0 && key.Type != Kind.Relation)
            yield return new(
                key,
                "Untagged objects",
                "Untagged and unused. Add tags or remove the object.",
                false
            );
        foreach (var (name, value) in feature.Tags)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(value))
                yield return new(key, "Empty tags", "Remove empty tag keys and values.", true);
            else if (name.Length > MaxTagLength || value.Length > MaxTagLength)
                yield return new(
                    key,
                    "Long tags",
                    $"Shorten tag keys and values to {MaxTagLength} characters.",
                    true
                );
            else if (name.Trim() != name || value.Trim() != value)
                yield return new(key, "Tag whitespace", $"Check whitespace around “{name}”.", false);
        }
        if (feature.Tags.ContainsKey("fixme") || feature.Tags.ContainsKey("FIXME"))
            yield return new(key, "Fixme tags", "Review the fixme tag.", false);
        if (feature.Tags.Count > 0)
            foreach (var issue in IdValidation.CheckTags(feature))
                yield return issue;

        if (key.Type == Kind.Node)
        {
            var p = feature.Position;
            if (!(p.X >= 0 && p.X <= Mercator.World && double.IsFinite(p.Y)))
                yield return new(key, "Invalid coordinates", "Check the node coordinates.", true);
            yield break;
        }
        if (key.Type == Kind.Relation)
        {
            var type = feature.Get("type");
            if (string.IsNullOrWhiteSpace(type))
                yield return new(key, "Missing relation type", "Add a relation type.", false);
            if (feature.Members.IsEmpty)
                yield return new(key, "Empty relations", "Relation has no members.", false);
            if (feature.Members.Any(m => m.Ref == key))
                yield return new(
                    key,
                    "Self-referencing relations",
                    "Remove the relation from its own members.",
                    true
                );
            bool incomplete = false;
            foreach (var member in feature.Members)
            {
                if (!items.TryGetValue(member.Ref, out var part))
                {
                    if (member.Ref.Id <= 0)
                        yield return new(
                            key,
                            "Missing local members",
                            $"Missing local member {member.Ref}.",
                            true
                        );
                    incomplete = true;
                }
                else if (type == "multipolygon")
                {
                    if (member.Ref.Type == Kind.Way && string.IsNullOrWhiteSpace(member.Role))
                        yield return new(
                            key,
                            "Missing roles",
                            $"Set the inner or outer role for {member.Ref}.",
                            false
                        );
                    if (part.Nodes.Any(id => !items.ContainsKey(Key.N(id))))
                        incomplete = true;
                }
            }
            // Bounding box downloads routinely omit distant members. Only test complete rings.
            if (!incomplete && type == "multipolygon" && RelationRings(items, feature).Length == 0)
                yield return new(
                    key,
                    "Invalid multipolygons",
                    "Check multipolygon rings, intersections and inner/outer roles.",
                    true
                );
            yield break;
        }

        var ids = feature.Nodes;
        if (ids.Length > 2000)
            yield return new(key, "Oversized ways", "Split this way into ways of at most 2,000 nodes.", true);
        if (ids.Length < 2)
        {
            yield return new(key, "Short ways", "A way needs at least two nodes.", true);
            yield break;
        }
        if (
            !feature.Closed
            && (feature.Get("area") == "yes" || IsBuilding(feature) && feature.Get("area") != "no")
        )
            yield return new(key, "Open areas", "Close the area by joining its first and last nodes.", true);
        var ring = IsArea(feature) ? new Coordinate[ids.Length] : null;
        Feature? previous = null;
        bool duplicate = false;
        bool missing = false;
        bool local = false;
        for (int i = 0; i < ids.Length; i++)
        {
            var node = items.GetValueOrDefault(Key.N(ids[i]));
            if (node == null)
            {
                missing = true;
                local |= ids[i] <= 0;
            }
            else if (ring != null)
                ring[i] = new(node.Position.X, node.Position.Y);
            if (i > 0 && (ids[i] == ids[i - 1] || node != null && previous?.Position == node.Position))
                duplicate = true;
            previous = node;
        }
        if (duplicate)
            yield return new(
                key,
                "Overlapping nodes",
                "Consecutive nodes overlap. Remove the zero-length segment.",
                true
            );
        if (missing)
            yield return new(
                key,
                local ? "Missing local nodes" : "Incomplete ways",
                local ? "Missing local node." : "Load missing nodes to check this way.",
                local
            );
        else if (
            ring != null
            && new IsValidOp(new Polygon(new LinearRing(ring))).ValidationError is { } error
        )
            yield return new(key, "Invalid areas", $"Invalid area: {error.Message}.", true);
    }
}
