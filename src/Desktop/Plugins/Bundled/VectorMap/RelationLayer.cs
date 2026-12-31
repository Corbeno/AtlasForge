using System.Collections.Immutable;
using Avalonia;

namespace AtlasForge;

internal sealed class RelationLayer
{
    internal static Shape? Geometry(Document doc, Feature relation)
    {
        var (rings, inverted, paths) = Osm.LoadedRelationGeometry(doc, relation);
        if (rings.Length == 0 && paths.Length == 0)
            return null;
        return new MultipartShape(relation, rings, paths, inverted)
        {
            IsArea = relation.Get("type") == "multipolygon" && relation.Get("area") != "no",
        };
    }

    readonly HashSet<Key> routeWays = [];
    readonly List<Shape> nearby = [];
    (long Revision, Rect View)? region;
    public long Revision { get; private set; }

    // Mesh workers cannot consult the live document. Keep member styles even when a
    // partial download prevents stitching, so the loaded edges still have a color.
    volatile ImmutableDictionary<Key, PenStyle> memberStyles = ImmutableDictionary<Key, PenStyle>.Empty;
    Document? document;

    public FeatureStyle Style(Shape shape, FeatureStyle previous)
    {
        var style = Cartography.Default(shape, previous);
        if (shape.Data.Key.Type == Kind.Relation && shape.Data.Get("type") is "multipolygon" or "boundary")
            return style with { Label = null, Stroke = Cartography.For(shape.Data, true) };
        var way = shape.Data;
        if (
            way.Key.Type == Kind.Way
            && (way.Tags.Count == 0 || (way.Tags.Count == 1 && way.Get("area") == "yes"))
            && memberStyles.TryGetValue(way.Key, out var stroke)
        )
            return style with { Stroke = stroke };
        return style;
    }

    public void Attach(Document? doc)
    {
        if (document != null)
            document.Changed -= Changed;
        Revision++;
        document = doc;
        routeWays.Clear();
        nearby.Clear();
        memberStyles = memberStyles.Clear();
        if (doc == null)
            return;
        doc.Changed += Changed;
        UpdateMembers(doc, doc.Items.Values);
    }

    void Changed(DocumentChange change)
    {
        if (routeWays.Count > 0 && change.AffectedKeys.Any(routeWays.Contains))
            Revision++;
        var relations = new List<Feature>();
        foreach (var edit in change.Edits)
        {
            if (edit.Before is { Key.Type: Kind.Relation } before)
                relations.Add(before);
            if (edit.After is { Key.Type: Kind.Relation } after)
                relations.Add(after);
        }
        if (relations.Count > 0 && document != null)
        {
            Revision++;
            UpdateMembers(document, relations);
        }
    }

    // Resolve each affected way once, then publish one immutable snapshot for workers.
    void UpdateMembers(Document doc, IEnumerable<Feature> features)
    {
        var ways = new HashSet<Key>();
        foreach (var feature in features)
            if (feature.Key.Type == Kind.Relation && feature.Get("type") is "multipolygon" or "route")
                foreach (var member in feature.Members)
                    if (member.Ref.Type == Kind.Way)
                        ways.Add(member.Ref);

        var styles = memberStyles.ToBuilder();
        foreach (var key in ways)
        {
            styles.Remove(key);
            routeWays.Remove(key);
            foreach (var parent in doc.Users(key))
            {
                if (parent.Type != Kind.Relation || doc.Find(parent) is not { } relation)
                    continue;
                switch (relation.Get("type"))
                {
                    case "route":
                        routeWays.Add(key);
                        break;
                    case "multipolygon" when !styles.ContainsKey(key):
                        styles[key] = Cartography.For(relation, true);
                        break;
                }
            }
        }
        memberStyles = styles.ToImmutable();
    }

    public IEnumerable<Shape> Routes(Rect view)
    {
        if (document == null)
            yield break;
        var index = document.Index;
        // Mesh publication and temporary hiding can happen without a route edit.
        // Recheck visibility only for members intersecting the cached viewport.
        if (region != (Revision, view))
        {
            region = (Revision, view);
            nearby.Clear();
            foreach (var key in routeWays)
                if (
                    index.Shapes.TryGetValue(key, out var shape)
                    && shape.Box.Left <= view.Right
                    && shape.Box.Right >= view.Left
                    && shape.Box.Top <= view.Bottom
                    && shape.Box.Bottom >= view.Top
                )
                    nearby.Add(shape);
        }
        foreach (var shape in nearby)
            if (!index.IsHidden(shape.Data.Key))
                yield return shape;
    }
}
