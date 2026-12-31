using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace AtlasForge;

internal sealed class Labels(Editor editor) : OverlayText, IDisposable
{
    protected override Control Surface => editor.Surface;
    internal readonly LabelCache Cache = new(editor.Surface, Ink("E1EBF2"));

    public void Dispose() => Cache.Dispose();

    readonly List<(Key Key, Point Center, double Radius)> markers = [];
    readonly Pen rim = new(Theme.Deep, 2);
    Rect drawnView;
    public bool Names;

    public Key? Pick(Point position)
    {
        if (!Names || editor.Camera.Overview || drawnView != editor.Camera.View)
            return null;
        foreach (var marker in markers)
            if ((position - marker.Center).ToVector().Length <= Math.Max(marker.Radius, UiMetrics.PickRadius))
                return marker.Key;
        return null;
    }

    public void Draw(Editor host, DrawingContext dc)
    {
        markers.Clear();
        drawnView = host.Camera.View;
        if (host.Camera.Overview)
            RegionNames(dc, host.Camera);
        else
            NamesOnMap(dc, host.Camera);
    }

    // The lowest standard tile levels only show land and water.
    static readonly (Point Position, string Text)[] continents =
    [
        (Mercator.Project(54, -107), "North America"),
        (Mercator.Project(-14, -58), "South America"),
        (Mercator.Project(53, 20), "Europe"),
        (Mercator.Project(14, 19), "Africa"),
        (Mercator.Project(53, 92), "Asia"),
        (Mercator.Project(-25, 134), "Oceania"),
        (Mercator.Project(-80, 12), "Antarctica"),
    ];

    void RegionNames(DrawingContext dc, Camera cam)
    {
        if (!Names || cam.Zoom >= RenderMetrics.ContinentCutoff || editor.TileSource is { IsReady: false })
            return;
        foreach (var (point, name) in continents)
        {
            var p = cam.Screen(point);
            var t = new FormattedText(
                name,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(TextElement.GetFontFamily(Surface), FontStyle.Normal, FontWeight.SemiBold),
                12,
                Ink("466778")
            );
            var start = p - new Point(t.Width / 2, t.Height / 2);
            if (
                start.X > 0
                && start.X + t.Width < Bounds.Width
                && start.Y > 75
                && start.Y < Bounds.Height - 35
            )
                dc.DrawText(t, start);
        }
    }

    void NamesOnMap(DrawingContext dc, Camera camera)
    {
        if (!Names || camera.Zoom < RenderMetrics.LabelZoom)
            return;
        foreach (var l in Cache.Place(camera, editor.Map))
        {
            var size = Cache.SizeOf(l.Text);
            var anchor = camera.Screen(l.Position);
            var rect = l.Background(anchor, size);
            var p = rect.Center;
            if (p.Y < 20 || p.Y > Bounds.Height - 20)
                continue;
            var start = p - new Point(size.Width / 2, size.Height / 2);
            if (rect.Left < 5 || rect.Right > Bounds.Width - 5)
                continue;
            if (rect.Top < 72 && rect.Right > Bounds.Width / 2 - 220 && rect.Left < Bounds.Width / 2 + 220)
                continue;
            if (rect.Top < 225 && rect.Right > Bounds.Width - 65)
                continue;
            if (rect.Bottom > Bounds.Height - 55 && (rect.Left < 140 || rect.Right > Bounds.Width - 265))
                continue;
            if (l.Marker == LabelMarker.Overlay)
            {
                if (anchor.Y + l.MarkerRadius > Bounds.Height)
                    continue;
                var active =
                    editor.Hover?.Data.Key == l.Key
                    || (editor.Selection.Count != 0 && editor.Selection.Contains(l.Key));
                dc.DrawEllipse(active ? Theme.Mint : Theme.Text, rim, anchor, l.MarkerRadius, l.MarkerRadius);
                markers.Add((l.Key, anchor, l.MarkerRadius));
            }
            dc.DrawRectangle(shadow, null, rect, 4, 4);
            Cache.Layout(l.Text).Draw(dc, start);
        }
    }
}
