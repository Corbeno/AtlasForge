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

internal sealed class NodeIcons(Func<IVertexDisplay?> display) : IDisposable
{
    const int Width = PinRenderer.Width;
    const int Height = PinRenderer.Height;
    readonly PinRenderer renderer = new();
    readonly Dictionary<(int, int), (Key Key, Point Anchor)> pins = [];
    readonly HashSet<(Cell Cell, int Index)> replaced = [];
    public long ReplacementVersion { get; private set; }
    readonly List<(NodeIcon Icon, Point Anchor)> visible = [];
    (Size Size, double Zoom, bool Show)? layout;
    long revision = -1;
    Rect coverage;
    Point center;
    Point translation;

    // Reuse one placement for both pin hit tests and the stroke pass's replacement dots.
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

    internal bool Visible(Camera camera) =>
        !camera.Overview
        && camera.Zoom >= Camera.EditingZoom
        && (display() is not { } provider || provider.NodeDetail(camera.Zoom) >= 0.5);

    // Either the GL pass or the overlay can run first for a new view.
    internal bool Update(MapRenderer map)
    {
        var camera = map.Camera;
        bool show = Visible(camera);
        var key = (camera.Size, camera.Zoom, show);
        translation = (center - camera.Center) * camera.Scale;
        if (
            layout != key
            || map.ChangedSince(revision, coverage)
            || Math.Abs(translation.X) > AdaptiveNodes.PanMargin
            || Math.Abs(translation.Y) > AdaptiveNodes.PanMargin
        )
        {
            bool hadPins = replaced.Count != 0;
            Arrange(camera, map.Scene, show);
            if (hadPins || replaced.Count != 0)
                ReplacementVersion++;
            layout = key;
        }
        revision = map.Revision;
        return visible.Count > 0;
    }

    internal void Arrange(Camera camera, Dictionary<Cell, Mesh> scene, bool show)
    {
        center = camera.Center;
        translation = default;
        pins.Clear();
        replaced.Clear();
        visible.Clear();
        if (!show)
            return;
        coverage = camera.View.Inflate((Height + AdaptiveNodes.PanMargin) / camera.Scale);
        foreach (var (cell, mesh) in scene)
        {
            if (mesh is not PreparedMesh prepared || !mesh.Bounds.Intersects(coverage))
                continue;
            foreach (var icon in prepared.Icons)
            {
                if (!coverage.Contains(icon.Position))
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

    readonly List<(NodeIcon Icon, Point Anchor)> moving = [];

    public void Draw(Editor e, DrawingContext dc, Mesh? preview)
    {
        Update(e.Map);
        drawnView = e.Camera.View;
        renderer.Draw(
            dc,
            visible,
            translation,
            e.Camera.Size,
            e.RenderScaling,
            e.Selection,
            e.Hover?.Data.Key
        );
        moving.Clear();
        if (preview is PreparedMesh { Icons.Length: > 0 } mesh && Visible(e.Camera))
        {
            foreach (var icon in mesh.Icons)
                moving.Add((icon, e.Camera.Screen(icon.Position)));
            renderer.Draw(dc, moving, default, e.Camera.Size, e.RenderScaling, [], null);
        }
    }

    public void Dispose() => renderer.Dispose();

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
        point -= translation;
        int x = (int)Math.Floor(point.X / Width);
        int y = (int)Math.Floor(point.Y / Height);
        for (int i = x - 1; i <= x + 1; i++)
        for (int j = y; j <= y + 1; j++)
            if (pins.TryGetValue((i, j), out var candidate) && renderer.Contains(point - candidate.Anchor))
                return candidate.Key;
        return null;
    }
}
