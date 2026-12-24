using Avalonia;
using Avalonia.Media;

namespace AtlasForge;

// Keep assembled paths outside the way mesh. A ring can span multiple mesh cells.
internal sealed class RelationLayer
{
    sealed record Outline(Point[][] Rings, Rect Bounds, Pen Edge);

    readonly Dictionary<Key, Outline> outlines = [];
    readonly HashSet<Key> routeWays = [];
    readonly Pen route = new(new SolidColorBrush(Color.FromArgb(110, 164, 130, 255)), 6);
    Document? document;

    public void Attach(Document? doc)
    {
        if (document != null)
            document.Changed -= Changed;
        document = doc;
        outlines.Clear();
        routeWays.Clear();
        if (doc == null)
            return;
        doc.Changed += Changed;
        foreach (var key in doc.Items.Keys)
            if (key.Type == Kind.Relation)
            {
                Update(key);
                if (doc.Items[key].Get("type") == "route")
                    routeWays.UnionWith(
                        doc.Items[key].Members.Where(m => m.Ref.Type == Kind.Way).Select(m => m.Ref)
                    );
            }
    }

    void Changed(DocumentChange change)
    {
        foreach (var edit in change.Edits)
        {
            if ((edit.Before ?? edit.After)!.Key.Type != Kind.Relation)
                continue;
            foreach (var member in (edit.Before?.Members ?? []).Concat(edit.After?.Members ?? []))
            {
                if (member.Ref.Type != Kind.Way)
                    continue;
                if (
                    document!
                        .Users(member.Ref)
                        .Any(k => k.Type == Kind.Relation && document.Find(k)?.Get("type") == "route")
                )
                    routeWays.Add(member.Ref);
                else
                    routeWays.Remove(member.Ref);
            }
        }
        var affected = new HashSet<Key>();
        foreach (var key in change.AffectedKeys)
            if (key.Type == Kind.Relation)
                affected.Add(key);
            else if (key.Type == Kind.Way)
                affected.UnionWith(document!.Users(key));
        foreach (var key in affected)
            Update(key);
    }

    void Update(Key key)
    {
        outlines.Remove(key);
        if (document!.Find(key) is not { } relation)
            return;
        var rings = Osm.RelationRings(document, relation);
        if (rings.Length == 0)
            return;
        var bounds = Shape.Extent(rings.SelectMany(r => r));
        var stroke = Cartography.For(relation, true);
        var edge = new Pen(new SolidColorBrush(Color.FromUInt32(0xff000000u | stroke.Color)), stroke.Width);
        outlines[key] = new(rings, bounds, edge);
    }

    public void Draw(Editor e, DrawingContext dc)
    {
        var cam = e.Camera;
        if (cam.Overview)
            return;
        foreach (var outline in outlines.Values)
        {
            if (!cam.View.Intersects(outline.Bounds))
                continue;
            var path = new StreamGeometry();
            using (var g = path.Open())
            {
                foreach (var ring in outline.Rings)
                {
                    g.BeginFigure(cam.Screen(ring[0]), false);
                    for (var i = 1; i < ring.Length - 1; i++)
                        g.LineTo(cam.Screen(ring[i]));
                    g.EndFigure(true);
                }
            }
            dc.DrawGeometry(null, outline.Edge, path);
        }
        if (routeWays.Count == 0)
            return;
        foreach (var shape in e.Doc.Index.Intersecting(cam.View))
        {
            if (!routeWays.Contains(shape.Data.Key))
                continue;
            for (var i = 1; i < shape.Points.Length; i++)
                dc.DrawLine(route, cam.Screen(shape.Points[i - 1]), cam.Screen(shape.Points[i]));
        }
    }

    public Key? Pick(Editor e, Point position)
    {
        if (e.Camera.Overview || outlines.Count == 0)
            return null;
        var hit = e.Doc.Index.Pick(e.Camera.World(position), UiMetrics.PickRadius / e.Camera.Scale);
        if (hit?.Data.Key.Type != Kind.Way)
            return null;
        // Use the same edge tolerance as ways. Nodes keep priority and Alt bypasses relation hits.
        Key? best = null;
        var size = double.PositiveInfinity;
        foreach (var key in e.Doc.Users(hit.Data.Key))
        {
            if (!outlines.TryGetValue(key, out var outline))
                continue;
            var bounds = outline.Bounds;
            if (bounds.Width * bounds.Height < size)
            {
                size = bounds.Width * bounds.Height;
                best = key;
            }
        }
        return best;
    }
}
