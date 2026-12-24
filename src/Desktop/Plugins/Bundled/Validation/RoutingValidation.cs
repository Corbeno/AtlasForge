using Avalonia;

namespace AtlasForge;

/// <summary>Checks a batch against one indexed document revision. Create a new instance after each change.</summary>
/// <param name="doc">Document to read on its owning thread.</param>
/// <param name="covered">Test for complete downloads at a position. Leave null for a local extract.</param>
/// <param name="presets">Optional immutable preset index for name and geometry checks.</param>
internal sealed partial class OsmValidator(
    Document doc,
    Func<Point, bool>? covered = null,
    OsmValidationPresets? presets = null
)
{
    // Adapted from iD disconnected_way, impossible_oneway and osm/tags (ISC).
    readonly HashSet<Key> visited = [];

    static bool Path(Feature f) =>
        f.Get("highway")
            is "path"
                or "footway"
                or "cycleway"
                or "bridleway"
                or "pedestrian"
                or "corridor"
                or "steps"
                or "ladder";

    static bool Road(Feature f) =>
        Path(f)
        || f.Get("highway")
            is "motorway"
                or "trunk"
                or "primary"
                or "secondary"
                or "tertiary"
                or "residential"
                or "motorway_link"
                or "trunk_link"
                or "primary_link"
                or "secondary_link"
                or "tertiary_link"
                or "unclassified"
                or "road"
                or "service"
                or "track"
                or "living_street"
                or "bus_guideway"
                or "busway";

    static bool Water(Feature f) =>
        f.Get("waterway")
            is "canal"
                or "ditch"
                or "drain"
                or "fish_pass"
                or "flowline"
                or "river"
                or "stream"
                or "tidal_channel"
                or "pressurised";

    static bool Has(Feature f, string key) => f.Get(key) is not ("" or "no");

    static bool Entrance(Feature n) => Has(n, "entrance") || n.Get("amenity") == "parking_entrance";

    bool Loaded(Feature n) => n.Key.Id < 0 || covered == null || covered(n.Position);

    IEnumerable<Feature> Parents(Key key)
    {
        foreach (var parent in doc.Users(key))
            if (doc.Find(parent) is { } f)
                yield return f;
    }

    bool Ferry(Feature f) =>
        f.Get("route") == "ferry"
        || Parents(f.Key).Any(r => r.Get("type") == "route" && r.Get("route") == "ferry");

    static bool HighwayArea(Feature f) => f.Get("type") == "multipolygon" && Road(f);

    bool Routable(Feature f) => Road(f) || f.Get("aerialway") is not ("" or "no" or "goods") || Ferry(f);

    /// <summary>Return each small isolated routing component once per batch, starting from a way, highway area or elevator. Large or partially loaded networks return no warning.</summary>
    public Key[] RoutingIsland(Feature start)
    {
        if (visited.Contains(start.Key))
            return [];
        bool candidate = start.Key.Type switch
        {
            Kind.Way => start.Get("golf") is not ("path" or "cartpath")
                && !Has(start, "aerialway")
                && Routable(start),
            Kind.Node => start.Get("highway") == "elevator",
            _ => HighwayArea(start),
        };
        if (!candidate)
            return [];

        // Bound interactive work even on a continent-sized connected network.
        const int maxFeatures = 50;
        const int maxVertices = 5000;
        var members = new HashSet<Key>();
        var queue = new Queue<Feature>();
        int vertices = 0;
        bool Add(Feature f)
        {
            if (!members.Add(f.Key))
                return true;
            if (!visited.Add(f.Key) || members.Count > maxFeatures)
                return false;
            queue.Enqueue(f);
            return true;
        }

        bool Visit(long id)
        {
            if (
                ++vertices > maxVertices
                || doc.Find(Key.N(id)) is not { } node
                || !Loaded(node)
                || Entrance(node)
            )
                return false;
            if (node.Get("highway") == "elevator" && !Add(node))
                return false;
            foreach (var way in Parents(node.Key))
            {
                if (way.Key.Type != Kind.Way)
                    continue;
                if (Routable(way) && !Add(way))
                    return false;
                foreach (var relation in Parents(way.Key))
                    if (HighwayArea(relation) && !Add(relation))
                        return false;
            }
            return true;
        }

        Add(start);
        while (queue.TryDequeue(out var f))
        {
            if (f.Key.Type == Kind.Node)
            {
                if (!Visit(f.Key.Id))
                    return [];
            }
            else if (f.Key.Type == Kind.Way)
            {
                if (f.Nodes.Length < 2 || !doc.Index.Shapes.ContainsKey(f.Key))
                    return [];
                foreach (var id in f.Nodes)
                    if (!Visit(id))
                        return [];
            }
            else
            {
                var outer = false;
                foreach (var m in f.Members)
                {
                    if (doc.Find(m.Ref) is not { } part || !doc.Index.Shapes.ContainsKey(m.Ref))
                        return [];
                    if (m.Role != "outer" || m.Ref.Type != Kind.Way)
                        continue;
                    outer = true;
                    foreach (var id in part.Nodes)
                        if (!Visit(id))
                            return [];
                }
                if (!outer)
                    return [];
            }
        }
        return members.OrderBy(k => k.Type == Kind.Way ? 0 : 1).ThenBy(k => k.Id).ToArray();
    }

    static int Direction(Feature f) =>
        f.Get("oneway") switch
        {
            "-1" or "reverse" => -1,
            "yes" or "1" or "true" => 1,
            "" when f.Get("conveying") == "backward" => -1,
            ""
                when f.Get("conveying") == "forward"
                    || f.Get("highway") == "motorway"
                    || f.Get("junction") == "roundabout"
                    || !Road(f) && Water(f) => 1,
            _ => 0,
        };

    bool Impossible(Feature way, Feature tip, bool first)
    {
        var direction = Direction(way);
        bool road = Road(way);
        if (direction == 0 || !road && !Water(way))
            return false;
        if (
            road ? Entrance(tip)
            : first ? tip.Get("natural") == "spring"
            : tip.Get("manhole") == "drain"
        )
            return false;
        var start = first == (direction == 1);
        var attached = false;
        foreach (var other in Parents(tip.Key))
        {
            if (other.Key == way.Key || other.Key.Type != Kind.Way)
                continue;
            if (
                road
                    ? Ferry(other) || Parents(other.Key).Any(HighwayArea)
                    : other.Get("natural") is "water" or "coastline"
            )
                return false;
            if (!(road ? Road(other) : Water(other)))
                continue;
            var flow = Direction(other);
            if (flow == 0 || doc.IsArea(other) || !doc.Index.Shapes.ContainsKey(other.Key))
                return false;
            if (
                (start == (flow == 1) ? other.Nodes[0] : other.Nodes[^1]) != tip.Key.Id
                || other.Nodes.Count(id => id == tip.Key.Id) > 1
            )
                return false;
            attached = true;
        }
        return road || attached;
    }
}
