using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace AtlasForge;

internal sealed class Labels(Editor editor) : OverlayText
{
    protected override Control Surface => editor.Surface;
    MapRenderer map => editor.Map;
    readonly LabelLayout labels = new();
    public bool Names;

    public void Draw(Editor host, DrawingContext dc)
    {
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
        Size Measure(string name)
        {
            var text = TextFor(name);
            return new(text.Width, text.Height);
        }
        labels.Update(camera, map.Revision, map.Scene.Values, Measure);
        foreach (var l in labels.Accepted)
        {
            var text = TextFor(l.Text);
            var rect = l.Background(camera.Screen(l.Position), new(text.Width, text.Height));
            var p = rect.Center;
            if (p.Y < 20 || p.Y > Bounds.Height - 20 || p.X < 0 || p.X > Bounds.Width)
                continue;
            var start = p - new Point(text.Width / 2, text.Height / 2);
            if (rect.Left < 5 || rect.Right > Bounds.Width - 5)
                continue;
            if (rect.Top < 72 && rect.Right > Bounds.Width / 2 - 220 && rect.Left < Bounds.Width / 2 + 220)
                continue;
            if (rect.Top < 225 && rect.Right > Bounds.Width - 65)
                continue;
            if (rect.Bottom > Bounds.Height - 55 && (rect.Left < 140 || rect.Right > Bounds.Width - 265))
                continue;
            dc.DrawRectangle(shadow, null, rect, 4, 4);
            dc.DrawText(text, start);
        }
    }
}
