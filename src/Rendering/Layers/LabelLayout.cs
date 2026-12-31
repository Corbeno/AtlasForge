using System.Runtime.CompilerServices;
using Avalonia;

namespace AtlasForge.Rendering;

/// <summary>Logical pixel distances used for candidate coverage and label collisions.</summary>
/// <param name="Guard">Pan distance before recalculating placement.</param>
/// <param name="Coverage">Extra margin for labels anchored outside the view.</param>
/// <param name="RepeatDistance">Minimum spacing between identical names.</param>
/// <param name="MaxWidth">Limits collision checks only. Text still draws in full.</param>
/// <param name="Padding">Width added after applying MaxWidth.</param>
/// <param name="Height">Minimum reserved label height.</param>
public sealed record LabelSpacing(
    int Guard,
    int Coverage,
    int RepeatDistance,
    int MaxWidth,
    int Padding,
    int Height
);

/// <summary>Reuse the layout across frames to keep visible labels stable as data arrives.</summary>
/// <param name="eligible">Choose labels to place at the current zoom. Null allows all text. Existing markers always reserve space.</param>
/// <param name="spacing">Placement policy in logical pixels.</param>
public class LabelLayout(Func<Label, double, bool>? eligible = null, LabelSpacing? spacing = null)
{
    readonly LabelSpacing policy = spacing ?? new(190, 270, 480, 480, 32, 50);
    int GridSize =>
        Math.Max(
            512,
            Math.Max(policy.RepeatDistance, Math.Max(policy.Height, policy.MaxWidth + policy.Padding))
        );

    /// <summary>Labels chosen by the last update. The next update can replace the contents.</summary>
    public readonly List<Label> Accepted = new();
    readonly List<(Label Label, bool Retained)> candidates = new();
    readonly HashSet<Key> retained = new();
    readonly Dictionary<(int, int), int> grid = new();
    readonly List<(Rect Box, string? Text, int Next)> reservations = [];

    // The repeat-distance grid is much too coarse for thousands of small point markers.
    const int Subdivisions = 16;
    double MarkerBin => (double)GridSize / Subdivisions;
    readonly Dictionary<(int, int), int> markerHeads = [];
    readonly List<(Rect Box, int Next)> markers = [];
    double maxRadius;

    int MarkerCell(double coordinate) => (int)Math.Floor(coordinate / MarkerBin);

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

    int Bin(double coordinate) => (int)Math.Floor(coordinate / GridSize);

    void Reserve(Rect box, string? text)
    {
        var bin = (Bin(box.Center.X), Bin(box.Center.Y));
        reservations.Add((box, text, grid.GetValueOrDefault(bin, -1)));
        grid[bin] = reservations.Count - 1;
    }

    Rect safe;
    long revision = -1;
    double zoom = -1;

    /// <summary>Number of times the layout was recalculated, excluding cached results.</summary>
    public int Updates { get; private set; }

    /// <summary>Reuse placement for small pans at the same zoom unless nearby meshes change.</summary>
    public void Update(MapRenderer map, Func<string, Size> measure)
    {
        if (
            zoom == map.Camera.Zoom
            && !map.ChangedSince(revision, safe.Inflate(policy.Coverage / map.Camera.Scale))
        )
            revision = map.Revision;
        Update(map.Camera, map.Revision, map.Scene.Values, measure);
    }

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
        safe = view.Inflate(policy.Guard / scale);
        var coverage = safe.Inflate(policy.Coverage / scale);
        candidates.Clear();
        grid.Clear();
        reservations.Clear();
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
                if (eligible == null || eligible(l, zoom))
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
        foreach (var (label, _) in candidates)
            Place(label, scale, measure(label.Text));
    }

    void Place(Label label, double scale, Size text)
    {
        // Anchor collision boxes to the world so panning leaves them unchanged.
        var anchor = label.Position * scale;
        var background = label.Background(anchor, text);
        // A conditional symbol and its text must both fit before reserving either.
        var hasMarker = label.Marker == LabelMarker.Overlay;
        var marker = new Rect(anchor, default(Size)).Inflate(label.MarkerRadius);
        var p = background.Center;
        int x = Bin(p.X);
        int y = Bin(p.Y);
        if (HitsPoint(background, x, y) || hasMarker && HitsPoint(marker, x, y))
            return;
        var width = Math.Min(text.Width, policy.MaxWidth) + policy.Padding;
        var height = Math.Max(background.Height, policy.Height);
        var rect = new Rect(p.X - width / 2, p.Y - height / 2, width, height);
        for (int i = x - 1; i <= x + 1; i++)
        for (int j = y - 1; j <= y + 1; j++)
        {
            if (!grid.TryGetValue((i, j), out int head))
                continue;
            for (int index = head; index >= 0; index = reservations[index].Next)
            {
                var (other, name, _) = reservations[index];
                var overlaps = other.Intersects(name is null ? background : rect);
                var repeated =
                    name == label.Text && (other.Center - p).ToVector().Length < policy.RepeatDistance;
                if (overlaps || repeated || hasMarker && other.Intersects(marker))
                    return;
            }
        }
        Reserve(rect, label.Text);
        if (hasMarker)
            Reserve(marker, null);
        Accepted.Add(label);
    }
}
