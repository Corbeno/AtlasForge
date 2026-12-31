using System.Buffers;
using System.Diagnostics;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.SceneGraph;

namespace AtlasForge;

// The same artwork supplies both the original vector outline for picking and the cached pins.
internal sealed class PinRenderer : IDisposable
{
    internal const int Width = 18;
    internal const int Height = 24;
    readonly Dictionary<string, StreamGeometry> symbols = [];
    readonly Pen rim = new(Brushes.Black, 1);
    StreamGeometry? outline;
    StreamGeometry Pin =>
        outline ??= StreamGeometry.Parse("M0 0 C-2 -4 -9 -10 -9 -15 A9 9 0 1 1 9 -15 C9 -10 2 -4 0 0 Z");

    internal bool Contains(Point offset) => Pin.FillContains(offset);

    static StreamGeometry Load(string name)
    {
        using var stream = typeof(PinRenderer).Assembly.GetManifestResourceStream(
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

    internal void DrawPin(DrawingContext dc, string symbol, Point anchor, bool active)
    {
        if (!symbols.TryGetValue(symbol, out var glyph))
            symbols[symbol] = glyph = Load(symbol);
        using var move = dc.PushTransform(Matrix.CreateTranslation(anchor.X, anchor.Y));
        dc.DrawGeometry(active ? Theme.Mint : Brushes.White, rim, Pin);
        dc.DrawGeometry(Brushes.Black, null, glyph);
    }

    const int MaxBatch = 256;
    PinAtlas? current;

    public void Dispose()
    {
        current?.Release();
        current = null;
    }

    internal void Draw(
        DrawingContext dc,
        List<(NodeIcon Icon, Point Anchor)> visible,
        Point translation,
        Size viewport,
        double scaling,
        IReadOnlyList<Key> selection,
        Key? hover
    )
    {
        if (current?.Scaling != scaling)
        {
            current?.Release();
            current = new PinAtlas(this, scaling);
        }
        var atlas = current;
        long started = Stopwatch.GetTimestamp();
        int capacity = Math.Min(visible.Count, MaxBatch);
        SpriteBatch? batch = null;
        void Flush()
        {
            if (batch == null)
                return;
            dc.Custom(batch);
            batch = null;
        }
        foreach (var (icon, position) in visible)
        {
            var anchor = position + translation;
            if (
                anchor.X < -Width
                || anchor.X > viewport.Width + Width
                || anchor.Y < -1
                || anchor.Y > viewport.Height + Height
            )
                continue;
            var active = hover == icon.Key || (selection.Count != 0 && selection.Contains(icon.Key));
            // Single hover/selection changes should never trigger an atlas build.
            if (
                (active && selection.Count <= 1) || atlas.Sheet(icon.Symbol, active, started) is not { } sheet
            )
            {
                Flush();
                // Short runs are common while the atlas is warming up.
                capacity = 16;
                DrawPin(dc, icon.Symbol, anchor, active);
            }
            else
            {
                batch ??= new SpriteBatch(atlas, viewport, capacity);
                batch.Add(atlas.SpriteAt(sheet, anchor));
                if (batch.Full)
                {
                    Flush();
                    capacity = Math.Min(capacity * 2, MaxBatch);
                }
            }
        }
        Flush();
    }

    readonly record struct Sprite(RenderTargetBitmap Image, Rect Source, Rect Destination);

    // Record one overlay command for consecutive cached pins. Keep the exact painter's
    // order around uncached artwork and selection highlights.
    sealed class SpriteBatch : ICustomDrawOperation
    {
        readonly PinAtlas owner;
        Sprite[] items;
        int count;
        public Rect Bounds { get; }

        internal SpriteBatch(PinAtlas sheets, Size size, int capacity)
        {
            items = ArrayPool<Sprite>.Shared.Rent(capacity);
            owner = sheets;
            owner.Retain();
            Bounds = new Rect(size);
        }

        internal bool Full => count == items.Length;

        internal void Add(Sprite sprite) => items[count++] = sprite;

        public void Render(ImmediateDrawingContext context)
        {
            foreach (ref readonly var item in items.AsSpan(0, count))
                context.DrawBitmap(item.Image, item.Source, item.Destination);
        }

        public bool HitTest(Point point) => false;

        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);

        public void Dispose()
        {
            if (items.Length == 0)
                return;
            ArrayPool<Sprite>.Shared.Return(items, true);
            items = [];
            owner.Release();
        }
    }

    // Avalonia can still be compositing an earlier frame after the window changes DPI.
    // The overlay owns one reference and each queued draw owns another.
    sealed class PinAtlas
    {
        readonly Dictionary<(string Symbol, bool Active), RenderTargetBitmap> images = [];
        int references = 1;

        const int Phases = 8;
        const int BuildBudgetMs = 2;
        readonly PinRenderer renderer;
        readonly int left;
        readonly int top;
        readonly int width;
        readonly int height;
        internal double Scaling { get; }

        internal PinAtlas(PinRenderer renderer, double scaling)
        {
            this.renderer = renderer;
            Scaling = scaling;
            // Include the one-pixel pen, an extra pixel for fractional phases, and a transparent gutter.
            left = (int)Math.Ceiling((Width + 1) * scaling / 2) + 1;
            top = (int)Math.Ceiling((Height + 0.5) * scaling) + 1;
            width = 2 * left + 1;
            height = top + (int)Math.Ceiling(scaling) + 3;
        }

        internal void Retain() => Interlocked.Increment(ref references);

        internal void Release()
        {
            if (Interlocked.Decrement(ref references) == 0)
                foreach (var bitmap in images.Values)
                    bitmap.Dispose();
        }

        RenderTargetBitmap BuildSheet(string symbol, bool active)
        {
            var sheet = new RenderTargetBitmap(new PixelSize(width * Phases, height * Phases));
            try
            {
                using var buffer = sheet.CreateDrawingContext();
                using var scale = buffer.PushTransform(Matrix.CreateScale(Scaling, Scaling));
                for (int i = 0; i < Phases; i++)
                for (int j = 0; j < Phases; j++)
                {
                    var origin = new Point(
                        i * width + left + (double)i / Phases,
                        j * height + top + (double)j / Phases
                    );
                    renderer.DrawPin(buffer, symbol, origin / Scaling, active);
                }
                return sheet;
            }
            catch
            {
                sheet.Dispose();
                throw;
            }
        }

        internal RenderTargetBitmap? Sheet(string symbol, bool active, long started)
        {
            if (images.TryGetValue((symbol, active), out var sheet))
                return sheet;
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds >= BuildBudgetMs)
                return null;
            return images[(symbol, active)] = BuildSheet(symbol, active);
        }

        // Subpixel positions keep the artwork at native resolution during a pan.
        internal Sprite SpriteAt(RenderTargetBitmap sheet, Point anchor)
        {
            var x = Math.Round(anchor.X * Scaling * Phases) / Phases;
            var y = Math.Round(anchor.Y * Scaling * Phases) / Phases;
            var px = Math.Floor(x);
            var py = Math.Floor(y);
            var src = new Rect((x - px) * Phases * width, (y - py) * Phases * height, width, height);
            return new(
                sheet,
                src,
                new Rect((px - left) / Scaling, (py - top) / Scaling, width / Scaling, height / Scaling)
            );
        }
    }
}
