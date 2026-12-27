using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AtlasForge;

/// <summary>Reuse the visible selection across pointer moves and short pans.</summary>
internal sealed class SelectionView
{
    IReadOnlyList<Key>? selection;
    readonly List<Shape> parts = [];
    long revision;
    RenderTargetBitmap? image;
    double pixelScale;
    Size size;
    Rect region;
    readonly List<Shape> visible = [];

    public void Clear()
    {
        image?.Dispose();
        image = null;
        selection = null;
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
        if (dragging || visible.Count < 2000)
        {
            draw(dc);
            return;
        }

        var origin = camera.Screen(region.TopLeft);
        if (image == null || scaling != pixelScale)
        {
            image?.Dispose();
            image = null;
            var pixels = PixelSize.FromSize(region.Size * camera.Scale, scaling);
            image = new RenderTargetBitmap(pixels, new Vector(96, 96) * scaling);
            pixelScale = scaling;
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
            // Expand relations once per snapshot, keeping direct selection separate for area bands.
            IEnumerable<Key> expanded = keys.Any(k => k.Type == Kind.Relation)
                ? Osm.Parts(doc, keys).Select(f => f.Key)
                : keys;
            parts.Clear();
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
