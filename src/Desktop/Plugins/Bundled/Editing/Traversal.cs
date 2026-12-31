namespace AtlasForge;

public sealed partial class EditingPlugin
{
    Feature[] Parents(Key key) =>
        editor.Doc.Users(key).Where(k => k.Type == Kind.Way).Select(k => editor.Doc.Items[k]).ToArray();

    void ZoomToSelection(double maxZoom = MapDefaults.MaxZoom)
    {
        var cam = editor.Camera;
        var points = Osm.Parts(editor.Doc, editor.Selection)
            .Where(f => editor.Doc.Index.Shapes.ContainsKey(f.Key))
            .SelectMany(f => editor.Doc.Index.Shapes[f.Key].Points)
            .ToArray();
        if (points.Length == 0)
            return;
        var bounds = Shape.Extent(points);
        cam.Center = bounds.Center;
        var scale = Math.Min(
            cam.Size.Width / Math.Max(1, bounds.Width),
            cam.Size.Height / Math.Max(1, bounds.Height)
        );
        cam.Zoom = Math.Clamp(
            MapDefaults.ReferenceZoom + Math.Log2(scale * 0.75),
            Camera.EditingZoom,
            maxZoom
        );
        // For very large relations the bounds center can be far from any member.
        if (!points.Any(p => cam.View.Contains(p)))
            cam.Center = points.MinBy(p => (p - bounds.Center).ToVector().Length);
        editor.View();
    }

    // The final node of a closed way repeats its first vertex.
    static int VertexCount(Feature way) => way.Nodes.Length - (way.Closed ? 1 : 0);

    bool CanNavigate(Feature feature, Shortcut action)
    {
        var key = feature.Key;
        if (key.Type == Kind.Way)
            return Endpoint(feature, action) != null;
        var parents = Parents(key);
        if (action == bindings.CycleParent)
            return parents.Length > 1;
        if (action == bindings.Child || parents.Length == 0)
            return false;
        if (action == bindings.Parent)
            return true;
        var way = parents.FirstOrDefault(w => w.Key == parent) ?? parents[0];
        var first = way.Nodes[0] == key.Id;
        var last = way.Nodes[VertexCount(way) - 1] == key.Id;
        if (action == bindings.FirstVertex)
            return !first;
        if (action == bindings.LastVertex)
            return !last;
        return way.Closed || (action == bindings.PreviousVertex ? !first : !last);
    }

    Key? Endpoint(Feature way, Shortcut action)
    {
        if (way.Nodes.Length == 0)
            return null;
        if (action == bindings.LastVertex)
            return editor.Doc.Find(Key.N(way.Nodes[VertexCount(way) - 1]))?.Key;
        return action == bindings.Child || action == bindings.FirstVertex
            ? editor.Doc.Find(Key.N(way.Nodes[0]))?.Key
            : null;
    }

    void NavigateSelection(Shortcut action)
    {
        if (action == bindings.ZoomSelection)
        {
            ZoomToSelection();
            return;
        }
        if (editor.Selected is not { } key)
            return;
        if (key.Type == Kind.Way)
        {
            if (editor.Doc.Find(key) is { } selected && Endpoint(selected, action) is { } endpoint)
            {
                parent = key;
                editor.Select(endpoint);
            }
            return;
        }
        var ways = Parents(key);
        if (ways.Length == 0)
            return;
        var index = Math.Max(0, Array.FindIndex(ways, w => w.Key == parent));
        if (action == bindings.CycleParent)
            index = (index + 1) % ways.Length;
        var way = ways[index];
        parent = way.Key;
        if (action == bindings.Parent)
        {
            editor.Select(parent);
            return;
        }
        if (action == bindings.CycleParent)
        {
            editor.Hover = editor.Doc.Index.Shapes.GetValueOrDefault(way.Key);
            editor.Surface.InvalidateVisual();
            return;
        }
        var count = VertexCount(way);
        int i = way.Nodes.IndexOf(key.Id);
        i =
            action == bindings.FirstVertex ? 0
            : action == bindings.LastVertex ? count - 1
            : i + (action == bindings.PreviousVertex ? -1 : 1);
        i = way.Closed ? (i + count) % count : Math.Clamp(i, 0, count - 1);
        var next = Key.N(way.Nodes[i]);
        if (editor.Doc.Find(next) is not { } node)
            return;
        editor.Select(next);
        var cam = editor.Camera;
        if (!cam.View.Contains(node.Position))
        {
            cam.Center = node.Position;
            editor.View();
        }
    }

    void ContinueLine(bool preview = false)
    {
        var keys = editor.Selection;
        var nodes = keys.Where(k => k.Type == Kind.Node).ToArray();
        var ways = keys.Where(k => k.Type == Kind.Way).Select(k => editor.Doc.Items[k]).ToArray();
        if (ways.Length == 0 && nodes.Length == 1)
            ways = Parents(nodes[0]);
        ways = ways.Where(w =>
                !w.Closed
                && w.Nodes.Length >= 2
                && (nodes.Length == 0 || nodes[0].Id == w.Nodes[0] || nodes[0].Id == w.Nodes[^1])
            )
            .ToArray();
        if (ways.Length != 1 || nodes.Length > 1)
            throw new InvalidOperationException("Select one line and optionally the endpoint to extend.");
        var way = ways[0];
        var start = nodes.Length == 1 && nodes[0].Id == way.Nodes[0];
        var endpoint = editor.Doc.Find(Key.N(start ? way.Nodes[0] : way.Nodes[^1]))
            ?? throw new InvalidOperationException("Missing endpoint.");
        if (preview)
            return;
        if (!editor.ActivateTool(Drawing.Way))
            return;
        extension = way;
        prepend = start;
        if (!start && editor.Doc.Index.Shapes.TryGetValue(way.Key, out var original))
            extensionLength = PathLength(original.Points);
        Draft.Add(endpoint);
        RefreshHint();
    }

    void Follow()
    {
        var draft = Draft;
        if (draft.Count == 0)
            return;
        var last = draft[^1].Key;
        var previous =
            draft.Count >= 2 ? draft[^2].Key.Id
            : extension == null ? (long?)null
            : extension.Nodes[prepend ? 1 : ^2];
        var candidates = new List<long>();
        foreach (var way in Parents(last).Where(w => w.Key != extension?.Key))
        {
            var count = way.Nodes.Length - (way.Closed ? 1 : 0);
            for (int i = 0; i < count; i++)
            {
                if (way.Nodes[i] != last.Id || (!way.Closed && (i == 0 || i == count - 1)))
                    continue;
                var left = way.Nodes[(i + count - 1) % count];
                var right = way.Nodes[(i + 1) % count];
                if (previous == left)
                    candidates.Add(right);
                if (previous == right)
                    candidates.Add(left);
            }
        }
        if (candidates.Count != 1 || editor.Doc.Find(Key.N(candidates[0])) is not { } next)
            throw new InvalidOperationException("Snap to two consecutive vertices on a single way first.");
        if (next.Key == draft[0].Key)
            Finish(true);
        else
        {
            draft.Add(next);
            RefreshHint();
        }
    }
}
