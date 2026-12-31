using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AtlasForge;

/// <summary>Reuse the visible selection across pointer moves and short pans.</summary>
internal sealed class SelectionView
{
    IReadOnlyList<Key>? selection;
    readonly List<Shape> parts = [];
    readonly HashSet<Key> memberWays = [];
    long revision;

    public bool IsAreaMember(Shape shape) => memberWays.Contains(shape.Data.Key);

    internal static MultipartShape? Area(Document doc, Key key) =>
        key.Type == Kind.Relation
        && doc.Index.RelationShapes.GetValueOrDefault(key) is MultipartShape { IsArea: true } area
            ? area
            : null;

    RenderTargetBitmap? image;
    double pixelScale;
    double mapScale;
    Size size;
    Rect region;
    readonly List<Shape> visible = [];

    public void Clear()
    {
        image?.Dispose();
        image = null;
        selection = null;
        memberWays.Clear();
        parts.Clear();
        visible.Clear();
    }

    // Rasterize the padded region once. The pointer and drag preview remain live.
    public void Draw(
        DrawingContext dc,
        Camera camera,
        double scaling,
        bool dragging,
        Action<DrawingContext> draw
    )
    {
        if (dragging)
        {
            draw(dc);
            return;
        }

        var origin = camera.Screen(region.TopLeft);
        if (image == null || scaling != pixelScale || camera.Scale != mapScale)
        {
            image?.Dispose();
            image = null;
            var pixels = PixelSize.FromSize(region.Size * camera.Scale, scaling);
            image = new RenderTargetBitmap(pixels, new Vector(96, 96) * scaling);
            pixelScale = scaling;
            mapScale = camera.Scale;
            using var buffer = image.CreateDrawingContext();
            using var translate = buffer.PushTransform(Matrix.CreateTranslation(-origin.X, -origin.Y));
            draw(buffer);
        }
        dc.DrawImage(image, new Rect(origin, image.Size));
    }

    public IReadOnlyList<Shape> Update(Document doc, IReadOnlyList<Key> keys, Rect view)
    {
        if (keys != selection || revision != doc.Revision)
        {
            // Keep member ways for handles, but stroke stitched boundaries only once.
            memberWays.Clear();
            parts.Clear();
            foreach (var key in keys)
                if (Area(doc, key) is { } area)
                {
                    parts.Add(area);
                    foreach (var member in area.Data.Members)
                        if (member.Ref.Type == Kind.Way)
                            memberWays.Add(member.Ref);
                }
            memberWays.ExceptWith(keys);
            IEnumerable<Key> expanded = keys.Any(k => k.Type == Kind.Relation)
                ? Osm.Parts(doc, keys).Select(f => f.Key)
                : keys;
            foreach (var key in expanded)
                if (doc.Index.Shapes.TryGetValue(key, out var part))
                    parts.Add(part);
            revision = doc.Revision;
            selection = keys;
        }
        else if (size == view.Size && region.Contains(view))
            return visible;

        image?.Dispose();
        image = null;
        visible.Clear();
        size = view.Size;
        region = view.Inflate(new Thickness(view.Width / 8, view.Height / 8));
        foreach (var shape in parts)
            if (
                shape.Box.Left <= region.Right
                && shape.Box.Right >= region.Left
                && shape.Box.Top <= region.Bottom
                && shape.Box.Bottom >= region.Top
            )
                visible.Add(shape);
        return visible;
    }
}
