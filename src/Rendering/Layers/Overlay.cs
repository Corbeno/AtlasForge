using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Key = AtlasForge.Core.Key;

namespace AtlasForge.Rendering;

/// <summary>State used to draw highlights and previews above the map.</summary>
/// <param name="Doc">Map being displayed.</param>
/// <param name="Selection">Highlighted feature keys.</param>
/// <param name="Hover">Current pointer target, if any.</param>
/// <param name="Drag">Node being dragged, if any.</param>
/// <param name="DragAt">Preview position in world coordinates.</param>
/// <param name="Mouse">Pointer position in logical surface pixels.</param>
/// <param name="Draft">Nodes of the unfinished drawing.</param>
/// <param name="CloseArea">Draw a closing segment for an area preview.</param>
public readonly record struct OverlayState(
    Document Doc,
    IReadOnlyList<Key> Selection,
    Shape? Hover,
    Feature? Drag,
    Point DragAt,
    Point Mouse,
    IReadOnlyList<Feature> Draft,
    bool CloseArea
);

/// <summary>Avalonia layer that displays tiles, labels and editing feedback. Use Editor.Surface to access the editor's instance.</summary>
/// <param name="map">Renderer that owns the camera and scene.</param>
/// <param name="tiles">Overview tile source.</param>
/// <param name="state">Read the current selection and pointer state when drawing.</param>
/// <param name="accent">Highlight brush.</param>
/// <param name="foreground">Text brush.</param>
/// <param name="outline">Border brush for point markers.</param>
public sealed class Overlay(
    MapRenderer map,
    Overview tiles,
    Func<OverlayState> state,
    IBrush accent,
    IBrush foreground,
    IBrush outline
) : Control
{
    static IBrush Ink(string hex) => new SolidColorBrush(Color.Parse("#" + hex));

    /// <summary>Show map names. Call InvalidateVisual after changing this flag.</summary>
    public bool Names = true;
    readonly Dictionary<string, FormattedText> cache = new();
    readonly IBrush shadow = Ink(MapColors.LabelShadow);
    readonly IBrush labelColor = Ink(MapColors.Label);
    readonly IBrush wash = Ink(MapColors.SelectionFill);
    readonly Pen selected = new(accent, 3);
    readonly Pen hover = new(Brushes.White, 2);
    readonly Pen guide = new(accent, 2, DashStyle.Dash);
    readonly Pen dot = new(outline, 1.5);
    readonly Pen rim = new(accent, 2);

    FormattedText TextFor(string s)
    {
        if (cache.TryGetValue(s, out var found))
            return found;
        if (cache.Count > RenderMetrics.LabelCacheLimit)
            cache.Clear();
        return cache[s] = new FormattedText(
            s,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface(TextElement.GetFontFamily(this), FontStyle.Normal, FontWeight.Medium),
            11.5,
            labelColor
        );
    }

    LabelLayout labels = new();

#if DEBUG
    /// <summary>Clear cached text and label positions after a Debug hot reload.</summary>
    public void RefreshAfterUpdate()
    {
        cache.Clear();
        labels = new();
        InvalidateVisual();
    }
#endif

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
        if (!Names || cam.Zoom >= RenderMetrics.ContinentCutoff || tiles.Ready != tiles.Total)
            return;
        foreach (var (point, name) in continents)
        {
            var p = cam.Screen(point);
            var t = new FormattedText(
                name,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(TextElement.GetFontFamily(this), FontStyle.Normal, FontWeight.SemiBold),
                12,
                Ink(MapColors.Continent)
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
        labels.Update(camera, map.Revision, map.Scene.Values, s => TextFor(s).Width);
        foreach (var l in labels.Accepted)
        {
            var p = camera.Screen(l.Position);
            if (p.Y < 20 || p.Y > Bounds.Height - 20 || p.X < 0 || p.X > Bounds.Width)
                continue;
            var text = TextFor(l.Text);
            var start = p - new Point(text.Width / 2, text.Height / 2);
            var rect = new Rect(start, new Size(text.Width, text.Height)).Inflate(new Thickness(5, 2));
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

    /// <summary>Draw the overlay using Avalonia's current drawing context.</summary>
    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        var cam = map.Camera;
        if (cam.Overview)
        {
            tiles.Draw(dc, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
            RegionNames(dc, cam);
            ScaleBar(dc, cam);
            return;
        }
        NamesOnMap(dc, cam);
        var interaction = state();
        void Mark(Point pt, bool active = false) =>
            dc.DrawEllipse(active ? accent : foreground, dot, pt, active ? 5 : 4, active ? 5 : 4);
        void Outline(Shape s, bool focused)
        {
            Point Pos(int i) =>
                cam.Screen(
                    interaction.Drag != null
                    && s.Data.Nodes.Length > 0
                    && s.Data.Nodes[i] == interaction.Drag.Key.Id
                        ? interaction.DragAt
                        : s.Points[i]
                );
            if (s.Points.Length == 1)
            {
                var p = cam.Screen(interaction.Drag == s.Data ? interaction.DragAt : s.Points[0]);
                dc.DrawEllipse(wash, focused ? rim : hover, p, 10, 10);
                Mark(p, focused);
                return;
            }
            var path = new StreamGeometry();
            using (var g = path.Open())
            {
                g.BeginFigure(Pos(0), s.Data.Area);
                for (int i = 1; i < s.Points.Length; i++)
                    g.LineTo(Pos(i));
                g.EndFigure(s.Data.Closed);
            }
            dc.DrawGeometry(focused && s.Data.Area ? wash : null, focused ? selected : hover, path);
            if (focused)
                for (int i = 0; i < s.Points.Length; i++)
                    Mark(Pos(i));
        }
        var doc = interaction.Doc;
        if (interaction.Hover != null && !interaction.Selection.Contains(interaction.Hover.Data.Key))
            Outline(interaction.Hover, false);
        if (interaction.Drag != null)
            foreach (var key in doc.Users(interaction.Drag.Key))
                if (doc.Index.Shapes.TryGetValue(key, out var way))
                    Outline(way, true);
        foreach (var k in interaction.Selection)
            if (doc.Index.Shapes.TryGetValue(k, out var sel))
                Outline(sel, true);
        if (interaction.Draft.Count > 0)
        {
            var points = interaction.Draft.Select(n => cam.Screen(n.Position)).ToArray();
            for (int i = 1; i < points.Length; i++)
                dc.DrawLine(selected, points[i - 1], points[i]);
            foreach (var p in points)
                Mark(p, true);
            var end = interaction.Hover == null ? interaction.Mouse : cam.Screen(interaction.Hover.Points[0]);
            dc.DrawLine(guide, points[^1], end);
            if (interaction.CloseArea)
                dc.DrawLine(guide, end, points[0]);
        }
        ScaleBar(dc, cam);
    }

    void ScaleBar(DrawingContext dc, Camera cam)
    {
        double unit = Mercator.Meters(cam.Center) / cam.Scale;
        var scale = new[]
        {
            1,
            2,
            5,
            10,
            20,
            50,
            100,
            200,
            500,
            1000,
            2000,
            5000,
            10000,
            20000,
            50000,
            100000,
            200000,
            500000,
            1000000,
            2000000,
            5000000,
            10000000,
            20000000,
        }.LastOrDefault(x => x <= unit * 105, 1);
        var a = new Point(22, Bounds.Height - 25);
        var b = a + new Point(scale / unit, 0);
        dc.DrawRectangle(shadow, null, new Rect(a.X - 9, a.Y - 24, b.X - a.X + 18, 34), 6, 6);
        dc.DrawLine(hover, a, b);
        dc.DrawLine(hover, a, a - new Point(0, 5));
        dc.DrawLine(hover, b, b - new Point(0, 5));
        dc.DrawText(TextFor(scale >= 1000 ? $"{scale / 1000} km" : $"{scale} m"), a - new Point(0, 20));
    }
}
