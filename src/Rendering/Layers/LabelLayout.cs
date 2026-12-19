using Avalonia;

namespace AtlasForge.Rendering;

// Layout in map coordinates with a padded guard band. Panning inside it only translates text.
// Preserve accepted object IDs when replacing a chunk, so arrivals don't displace visible names.
/// <summary>Places readable names without overlaps. Reuse one layout across frames to keep labels stable.</summary>
public class LabelLayout
{
    /// <summary>Labels chosen by the last update. The next update can replace the contents.</summary>
    public readonly List<Label> Accepted = new();
    readonly List<Label> candidates = new();
    readonly HashSet<Key> retained = new();
    readonly Dictionary<(int, int), List<(Rect Box, Label Label)>> grid = new();
    Rect safe;
    long revision = -1;
    double zoom = -1;

    /// <summary>Number of times the layout was recalculated, excluding cached results.</summary>
    public int Updates { get; private set; }

    /// <summary>Refresh the chosen labels if the view or geometry changed.</summary>
    /// <param name="camera">Current view and scale.</param>
    /// <param name="sceneRevision">MapRenderer.Revision, or a number that changes with your meshes.</param>
    /// <param name="scene">Meshes containing label candidates.</param>
    /// <param name="measure">Return the rendered text width in logical pixels.</param>
    public void Update(
        Camera camera,
        long sceneRevision,
        IEnumerable<Mesh> scene,
        Func<string, double> measure
    )
    {
        var view = camera.View;
        if (
            sceneRevision == revision
            && camera.Zoom == zoom
            && safe.Contains(view.TopLeft)
            && safe.Contains(view.BottomRight)
        )
            return;
        Updates++;
        double scale = camera.Scale;
        retained.Clear();
        if (Math.Abs(camera.Zoom - zoom) < 1)
            foreach (var l in Accepted)
                retained.Add(l.Key);
        zoom = camera.Zoom;
        revision = sceneRevision;
        safe = view.Inflate(RenderMetrics.LabelGuard / scale);
        var coverage = safe.Inflate(RenderMetrics.LabelCoverage / scale);
        candidates.Clear();
        grid.Clear();
        Accepted.Clear();
        foreach (var mesh in scene)
        {
            if (!mesh.Bounds.Intersects(coverage))
                continue;
            foreach (var l in mesh.Labels)
                if (
                    l.Text.Length <= RenderMetrics.LabelMaxChars
                    && coverage.Contains(l.Position)
                    && zoom >= RenderMetrics.LabelZoom + l.Priority * RenderMetrics.LabelPriorityStep
                )
                    candidates.Add(l);
        }
        candidates.Sort(
            (a, b) =>
            {
                int n = retained.Contains(b.Key).CompareTo(retained.Contains(a.Key));
                if (n == 0)
                    n = a.Priority.CompareTo(b.Priority);
                if (n == 0)
                    n = a.Key.Type.CompareTo(b.Key.Type);
                return n != 0 ? n : a.Key.Id.CompareTo(b.Key.Id);
            }
        );
        foreach (var l in candidates)
        {
            // Use fixed global bins only to find neighbors. The decision uses actual map distances.
            var p = l.Position * scale;
            int x = (int)Math.Floor(p.X / RenderMetrics.LabelGrid);
            int y = (int)Math.Floor(p.Y / RenderMetrics.LabelGrid);
            var width = Math.Min(measure(l.Text), RenderMetrics.LabelMaxWidth) + RenderMetrics.LabelPadding;
            var rect = new Rect(
                p.X - width / 2,
                p.Y - RenderMetrics.LabelHeight / 2d,
                width,
                RenderMetrics.LabelHeight
            );
            bool blocked = false;
            for (int i = x - 1; i <= x + 1 && !blocked; i++)
            for (int j = y - 1; j <= y + 1 && !blocked; j++)
            {
                if (!grid.TryGetValue((i, j), out var neighbors))
                    continue;
                foreach (var (other, label) in neighbors)
                    if (
                        other.Intersects(rect)
                        || (
                            label.Text == l.Text
                            && (other.Center - p).ToVector().Length < RenderMetrics.LabelRepeatDistance
                        )
                    )
                    {
                        blocked = true;
                        break;
                    }
            }
            if (blocked)
                continue;
            if (!grid.TryGetValue((x, y), out var bucket))
                grid[(x, y)] = bucket = new();
            bucket.Add((rect, l));
            Accepted.Add(l);
        }
    }
}
