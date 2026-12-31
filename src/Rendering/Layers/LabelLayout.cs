using System.Runtime.CompilerServices;
using Avalonia;

namespace AtlasForge.Rendering;

// Layout in map coordinates with a padded guard band. Panning inside it only translates text.
// Preserve accepted object IDs when replacing a chunk, so arrivals don't displace visible names.
/// <summary>Places readable names without overlaps. Reuse one layout across frames to keep labels stable.</summary>
public class LabelLayout
{
    /// <summary>Labels chosen by the last update. The next update can replace the contents.</summary>
    public readonly List<Label> Accepted = new();
    readonly List<(Label Label, bool Retained)> candidates = new();
    readonly HashSet<Key> retained = new();
    readonly Dictionary<(int, int), List<(Rect Box, Label? Label)>> grid = new();

    // The repeat-distance grid is much too coarse for thousands of small point markers.
    const int Subdivisions = 16;
    const int MarkerBin = RenderMetrics.LabelGrid / Subdivisions;
    readonly Dictionary<(int, int), int> markerHeads = [];
    readonly List<(Rect Box, int Next)> markers = [];
    double maxRadius;

    static int MarkerCell(double coordinate) => (int)Math.Floor(coordinate / MarkerBin);

    void ReservePoint(Point anchor, double radius)
    {
        var cell = (MarkerCell(anchor.X), MarkerCell(anchor.Y));
        var box = new Rect(anchor, default(Size)).Inflate(radius);
        markers.Add((box, markerHeads.GetValueOrDefault(cell, -1)));
        markerHeads[cell] = markers.Count - 1;
        maxRadius = Math.Max(radius, maxRadius);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    bool HitsPoint(Rect box, int x, int y)
    {
        if (markers.Count == 0)
            return false;
        // Preserve the original three-by-three search window for oversized plugin symbols.
        int left = Math.Max((x - 1) * Subdivisions, MarkerCell(box.Left - maxRadius));
        int right = Math.Min((x + 2) * Subdivisions - 1, MarkerCell(box.Right + maxRadius));
        int top = Math.Max((y - 1) * Subdivisions, MarkerCell(box.Top - maxRadius));
        int bottom = Math.Min((y + 2) * Subdivisions - 1, MarkerCell(box.Bottom + maxRadius));
        for (int i = left; i <= right; i++)
        for (int j = top; j <= bottom; j++)
        {
            if (!markerHeads.TryGetValue((i, j), out int index))
                continue;
            for (; index >= 0; index = markers[index].Next)
                if (markers[index].Box.Intersects(box))
                    return true;
        }
        return false;
    }

    static int Bin(double coordinate) => (int)Math.Floor(coordinate / RenderMetrics.LabelGrid);

    void Reserve(Rect box, Label? label)
    {
        var bin = (Bin(box.Center.X), Bin(box.Center.Y));
        if (!grid.TryGetValue(bin, out var bucket))
            grid[bin] = bucket = new();
        bucket.Add((box, label));
    }

    Rect safe;
    long revision = -1;
    double zoom = -1;

    /// <summary>Number of times the layout was recalculated, excluding cached results.</summary>
    public int Updates { get; private set; }

    /// <summary>Refresh the chosen labels if the view or geometry changed.</summary>
    /// <param name="camera">Current view and scale.</param>
    /// <param name="sceneRevision">MapRenderer.Revision, or a number that changes with your meshes.</param>
    /// <param name="scene">Meshes containing label candidates.</param>
    /// <param name="measure">Return the rendered text size in logical pixels before padding.</param>
    public void Update(Camera camera, long sceneRevision, IEnumerable<Mesh> scene, Func<string, Size> measure)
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
        markers.Clear();
        markerHeads.Clear();
        maxRadius = 0;
        Accepted.Clear();
        foreach (var mesh in scene)
        {
            if (!mesh.Bounds.Intersects(coverage))
                continue;
            foreach (var l in mesh.Labels)
            {
                if (!coverage.Contains(l.Position))
                    continue;
                // Protect named markers even when their own text loses a collision.
                if (l.Marker == LabelMarker.Existing)
                    ReservePoint(l.Position * scale, l.MarkerRadius);
                if (
                    l.Text.Length <= RenderMetrics.LabelMaxChars
                    && zoom >= RenderMetrics.LabelZoom + l.Priority * RenderMetrics.LabelPriorityStep
                )
                    candidates.Add((l, retained.Contains(l.Key)));
            }
        }
        candidates.Sort(
            static (left, right) =>
            {
                var a = left.Label;
                var b = right.Label;
                int n = right.Retained.CompareTo(left.Retained);
                if (n == 0)
                    n = a.Priority.CompareTo(b.Priority);
                if (n == 0)
                    n = ((int)a.Key.Type).CompareTo((int)b.Key.Type);
                return n != 0 ? n : a.Key.Id.CompareTo(b.Key.Id);
            }
        );
        foreach (var (l, _) in candidates)
        {
            // Use fixed global bins only to find neighbors. The decision uses actual map distances.
            var text = measure(l.Text);
            var anchor = l.Position * scale;
            var background = l.Background(anchor, text);
            // A conditional symbol and its text must both fit before reserving either.
            var hasMarker = l.Marker == LabelMarker.Overlay;
            var marker = new Rect(anchor, default(Size)).Inflate(l.MarkerRadius);
            var p = background.Center;
            int x = Bin(p.X);
            int y = Bin(p.Y);
            if (HitsPoint(background, x, y) || hasMarker && HitsPoint(marker, x, y))
                continue;
            var width = Math.Min(text.Width, RenderMetrics.LabelMaxWidth) + RenderMetrics.LabelPadding;
            var height = Math.Max(background.Height, RenderMetrics.LabelHeight);
            var rect = new Rect(p.X - width / 2, p.Y - height / 2, width, height);
            bool blocked = false;
            for (int i = x - 1; i <= x + 1 && !blocked; i++)
            for (int j = y - 1; j <= y + 1 && !blocked; j++)
            {
                if (!grid.TryGetValue((i, j), out var neighbors))
                    continue;
                foreach (var (other, label) in neighbors)
                {
                    var overlaps = other.Intersects(label is null ? background : rect);
                    var repeated =
                        label?.Text == l.Text
                        && (other.Center - p).ToVector().Length < RenderMetrics.LabelRepeatDistance;
                    if (overlaps || repeated || hasMarker && other.Intersects(marker))
                    {
                        blocked = true;
                        break;
                    }
                }
            }
            if (blocked)
                continue;
            Reserve(rect, l);
            if (hasMarker)
                Reserve(marker, null);
            Accepted.Add(l);
        }
    }
}
