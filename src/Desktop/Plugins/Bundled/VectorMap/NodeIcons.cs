using System.Xml.Linq;
using Avalonia;
using Avalonia.Media;

namespace AtlasForge;

internal readonly record struct NodeIcon(Key Key, Point Position, string Symbol, int TaggedIndex)
{
    // Artwork follows the point presets in assets/iD-presets.zip.
    internal static string? SymbolFor(Feature f)
    {
        if (f.Key.Type != Kind.Node || f.Tags.Count == 0)
            return null;
        if (f.Get("natural") == "tree")
            return "roentgen-tree";
        if (f.Get("emergency") == "fire_hydrant")
            return "temaki-fire_hydrant";
        return f.Get("amenity") switch
        {
            "bench" => "temaki-bench",
            "bbq" => "maki-bbq",
            "bicycle_parking" => "temaki-bicycle_parked",
            "bicycle_rental" => "temaki-bicycle_rental",
            "drinking_water" or "water_point" => "maki-drinking-water",
            "waste_basket" => "maki-waste-basket",
            "recycling" => "maki-recycling",
            "shelter" => "maki-shelter",
            "fountain" => "temaki-fountain",
            "parking" => "temaki-car_parked",
            "toilets" => "maki-toilet",
            "cafe" => "maki-cafe",
            "restaurant" => "maki-restaurant",
            "fast_food" => "maki-fast-food",
            "bar" => "maki-bar",
            "pub" => "maki-beer",
            "fuel" => "maki-fuel",
            "pharmacy" => "maki-pharmacy",
            "hospital" => "maki-hospital",
            "clinic" or "doctors" => "maki-doctor",
            "school" => "maki-school",
            "library" => "maki-library",
            "bank" => "maki-bank",
            "atm" => "temaki-atm2",
            "post_box" => "temaki-post_box",
            "post_office" => "maki-post",
            "vending_machine" => "temaki-vending_machine",
            "bus_station" => "temaki-bus",
            _ => null,
        }
            ?? f.Get("leisure") switch
            {
                "picnic_table" => "maki-picnic-site",
                "playground" => "maki-playground",
                _ => null,
            }
            ?? f.Get("highway") switch
            {
                "bus_stop" => "temaki-bus",
                "street_lamp" => "temaki-street_lamp_arm",
                _ => null,
            }
            ?? f.Get("tourism") switch
            {
                "information" => "maki-information",
                "picnic_site" => "maki-picnic-site",
                "museum" => "temaki-museum",
                "camp_site" => "maki-campsite",
                _ => null,
            }
            ?? f.Get("shop") switch
            {
                "supermarket" => "maki-grocery",
                "bakery" => "maki-bakery",
                "hairdresser" => "temaki-beauty_salon",
                "" or "no" or "vacant" => null,
                _ => "maki-shop",
            };
    }
}

internal sealed class NodeIcons(Func<IVertexDisplay?> display)
{
    const int Width = 18;
    const int Height = 24;
    readonly Dictionary<string, StreamGeometry> symbols = [];
    readonly Dictionary<(int, int), (Key Key, Point Anchor)> pins = [];
    readonly Pen rim = new(Brushes.Black, 1);
    StreamGeometry? outline;
    StreamGeometry Pin =>
        outline ??= StreamGeometry.Parse("M0 0 C-2 -4 -9 -10 -9 -15 A9 9 0 1 1 9 -15 C9 -10 2 -4 0 0 Z");
    readonly HashSet<(Cell Cell, int Index)> replaced = [];
    readonly List<(NodeIcon Icon, Point Anchor)> visible = [];
    (long Revision, int Cells, Point Center, Size Size, double Zoom, bool Show)? layout;
    Rect drawnView;

    internal static Mesh Build(Cell cell, Shape[] items, Func<Shape, FeatureStyle> style, MeshLayer[] extra)
    {
        List<NodeIcon> icons = [];
        int taggedCount = 0;
        FeatureStyle Resolve(Shape shape)
        {
            var paint = style(shape);
            // Mesh.Build emits tagged strokes in the same order it requests styles.
            if (shape.Points.Length != 1 || shape.HoverOnly || shape.Data.Tags.Count == 0)
                return paint;
            int index = taggedCount++;
            if (shape.WayUses != 0 || paint.Size <= 0 || NodeIcon.SymbolFor(shape.Data) is not { } symbol)
                return paint;
            icons.Add(new(shape.Data.Key, shape.Points[0], symbol, index));
            return paint with { LabelGap = Math.Max(paint.LabelGap, Height + 3 - paint.Size / 2d) };
        }
        return new PreparedMesh(cell, Mesh.Build(cell, items, Resolve, extra)) { Icons = icons.ToArray() };
    }

    static StreamGeometry Load(string name)
    {
        using var stream = typeof(NodeIcons).Assembly.GetManifestResourceStream(
            $"AtlasForge.Icons.{name}.svg"
        )!;
        var svg = XElement.Load(stream);
        var path = string.Join(" ", svg.Elements().Select(p => p.Attribute("d")!.Value));
        var size = (double?)svg.Attribute("width") ?? 15;
        var geometry = StreamGeometry.Parse("F1 " + path);
        geometry.Transform = new MatrixTransform(
            Matrix.CreateTranslation(-size / 2, -size / 2)
                * Matrix.CreateScale(13 / size, 13 / size)
                * Matrix.CreateTranslation(0, -15)
        );
        return geometry;
    }

    bool Visible(Camera camera) =>
        !camera.Overview
        && camera.Zoom >= Camera.EditingZoom
        && (display() is not { } provider || provider.NodeDetail(camera.Zoom) >= 0.5);

    // Either the GL pass or the overlay can run first for a new view.
    internal bool Update(MapRenderer map)
    {
        var camera = map.Camera;
        bool show = Visible(camera);
        var key = (map.Revision, map.Scene.Count, camera.Center, camera.Size, camera.Zoom, show);
        if (layout != key)
        {
            Arrange(camera, map.Scene, show);
            layout = key;
        }
        return visible.Count > 0;
    }

    internal void Arrange(Camera camera, Dictionary<Cell, Mesh> scene, bool show)
    {
        pins.Clear();
        replaced.Clear();
        visible.Clear();
        if (!show)
            return;
        var bounds = camera.View.Inflate(Height / camera.Scale);
        foreach (var (cell, mesh) in scene)
        {
            if (mesh is not PreparedMesh prepared || !mesh.Bounds.Intersects(bounds))
                continue;
            foreach (var icon in prepared.Icons)
            {
                if (!bounds.Contains(icon.Position))
                    continue;
                var anchor = camera.Screen(icon.Position);
                if (!Place(icon.Key, anchor))
                    continue;
                replaced.Add((cell, icon.TaggedIndex));
                visible.Add((icon, anchor));
            }
        }
    }

    internal bool ReplacesDot(Cell cell, int index) => replaced.Contains((cell, index));

    public void Draw(Editor e, DrawingContext dc)
    {
        Update(e.Map);
        drawnView = e.Camera.View;
        foreach (var (icon, anchor) in visible)
        {
            var active = e.Selection.Contains(icon.Key) || e.Hover?.Data.Key == icon.Key;
            DrawPin(dc, icon.Symbol, anchor, active);
        }
    }

    internal void DrawPin(DrawingContext dc, string symbol, Point anchor, bool active)
    {
        if (!symbols.TryGetValue(symbol, out var glyph))
            symbols[symbol] = glyph = Load(symbol);
        using var move = dc.PushTransform(Matrix.CreateTranslation(anchor.X, anchor.Y));
        dc.DrawGeometry(active ? Theme.Mint : Brushes.White, rim, Pin);
        dc.DrawGeometry(Brushes.Black, null, glyph);
    }

    // Search adjacent buckets too so cell edges and small pans don't change spacing.
    internal bool Place(Key key, Point anchor)
    {
        int x = (int)Math.Floor(anchor.X / Width);
        int y = (int)Math.Floor(anchor.Y / Height);
        for (int i = x - 1; i <= x + 1; i++)
        for (int j = y - 1; j <= y + 1; j++)
            if (
                pins.TryGetValue((i, j), out var other)
                && Math.Abs(other.Anchor.X - anchor.X) < Width
                && Math.Abs(other.Anchor.Y - anchor.Y) < Height
            )
                return false;
        pins.Add((x, y), (key, anchor));
        return true;
    }

    public Key? Pick(Editor e, Point point) =>
        Visible(e.Camera) && drawnView == e.Camera.View ? Hit(point) : null;

    internal Key? Hit(Point point)
    {
        int x = (int)Math.Floor(point.X / Width);
        int y = (int)Math.Floor(point.Y / Height);
        for (int i = x - 1; i <= x + 1; i++)
        for (int j = y; j <= y + 1; j++)
            if (pins.TryGetValue((i, j), out var candidate) && Pin.FillContains(point - candidate.Anchor))
                return candidate.Key;
        return null;
    }
}
