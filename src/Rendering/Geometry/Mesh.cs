using System.Collections.Immutable;
using Avalonia;
using LibTessDotNet;

namespace AtlasForge.Rendering;

/// <summary>One triangle vertex. Group three consecutive vertices per triangle.</summary>
/// <param name="X">Horizontal distance from Cell.Origin in world units.</param>
/// <param name="Y">Vertical distance from Cell.Origin in world units.</param>
/// <param name="Color">Packed color from Mesh.Rgb.</param>
public readonly record struct Fill(float X, float Y, uint Color);

/// <summary>Use cell-relative endpoints. For a point, use the same endpoint twice.</summary>
/// <param name="X">Start X relative to Cell.Origin.</param>
/// <param name="Y">Start Y relative to Cell.Origin.</param>
/// <param name="X2">End X relative to Cell.Origin.</param>
/// <param name="Y2">End Y relative to Cell.Origin.</param>
/// <param name="Width">Line width or point diameter in logical pixels.</param>
/// <param name="Color">Packed color from Mesh.Rgb.</param>
/// <param name="Dash">Dash length in logical pixels, zero for solid, -1 for a vertex or -2 for a tagged point.</param>
/// <param name="Distance">World distance along the line before this segment, to keep dashes aligned.</param>
public readonly record struct Stroke(
    float X,
    float Y,
    float X2,
    float Y2,
    float Width,
    uint Color,
    float Dash,
    float Distance
);

/// <summary>A possible map label. LabelLayout chooses which ones fit.</summary>
/// <param name="Key">Feature to label.</param>
/// <param name="Position">Anchor in world coordinates.</param>
/// <param name="Text">Name to display.</param>
/// <param name="Priority">Lower numbers appear at lower zoom levels and win more collisions.</param>
public record Label(Key Key, Point Position, string Text, int Priority)
{
    /// <summary>How to draw and reserve the symbol at the label anchor.</summary>
    public LabelMarker Marker { get; init; }

    /// <summary>Symbol radius in logical pixels.</summary>
    public double MarkerRadius { get; init; }

    /// <summary>Space above the symbol in logical pixels.</summary>
    public double Gap { get; init; }

    /// <summary>Center the background on the anchor or place it above its marker.</summary>
    /// <param name="anchor">Projected feature position in logical pixels.</param>
    /// <param name="text">Measured text size before padding.</param>
    public Rect Background(Point anchor, Size text)
    {
        var width = text.Width + 10;
        var height = text.Height + 4;
        var top = Marker != LabelMarker.None ? anchor.Y - MarkerRadius - Gap - height : anchor.Y - height / 2;
        return new Rect(anchor.X - width / 2, top, width, height);
    }

    /// <summary>Use the midpoint along a line or the center of an area's bounding box.</summary>
    public static Point Anchor(Shape shape)
    {
        if (shape.Points.Length == 1 || shape.IsArea)
            return shape.Box.Center;
        var p = shape.Points;
        double length = 0;
        for (int i = 1; i < p.Length; i++)
            length += (p[i] - p[i - 1]).ToVector().Length;
        double remaining = length / 2;
        for (int i = 1; i < p.Length; i++)
        {
            var d = p[i] - p[i - 1];
            double len = d.ToVector().Length;
            if (len > 0 && remaining <= len)
                return p[i - 1] + d * (remaining / len);
            remaining -= len;
        }
        return p[0];
    }
}

/// <summary>Groups of strokes in drawing order. Use these values to index Mesh.Starts.</summary>
public enum StrokeLayer
{
    /// <summary>Lines without casing. Area boundaries go in AreaOutlines.</summary>
    Outline,

    /// <summary>Wider background strokes that give roads their edges.</summary>
    Casing,

    /// <summary>Ordinary roads and other lines drawn over their edges.</summary>
    Road,

    /// <summary>Major roads drawn above ordinary roads.</summary>
    Arterial,

    /// <summary>Untagged nodes shown when vertex display is enabled.</summary>
    Vertex,

    /// <summary>Tagged nodes such as shops and trees.</summary>
    TaggedPoint,
}

/// <summary>A segment in world coordinates. Width and dash length use logical pixels.</summary>
/// <param name="A">Start point.</param>
/// <param name="B">End point.</param>
/// <param name="Width">Stroke width.</param>
/// <param name="Color">Color as 0xRRGGBB.</param>
/// <param name="Dash">Zero for a solid line.</param>
public readonly record struct MapLine(Point A, Point B, float Width, uint Color, float Dash = 0);

/// <summary>Zoom limits affect drawing only. Each cell reuses its mesh across zoom levels.</summary>
/// <param name="Order">VectorMap uses steps of 100. Use 150 between casings and roads.</param>
/// <param name="Build">Thread-safe generator returning world-space lines.</param>
/// <param name="MinZoom">First visible zoom.</param>
/// <param name="MaxZoom">Last visible zoom.</param>
public readonly record struct MeshLayer(
    int Order,
    Func<Cell, IReadOnlyList<Shape>, IEnumerable<MapLine>> Build,
    double MinZoom = 0,
    double MaxZoom = double.MaxValue
);

/// <summary>Drawing data for one map cell. Treat the arrays as read-only once published.</summary>
/// <param name="Bounds">World rectangle covering the geometry, which may extend beyond the cell.</param>
/// <param name="Fills">Triangle vertices relative to the cell origin.</param>
/// <param name="Lines">Segments and points grouped in StrokeLayer order.</param>
/// <param name="Starts">Offsets into Lines. Layer i uses Starts[i] through Starts[i+1] exclusive. End with Lines.Length.</param>
/// <param name="Labels">Label candidates with absolute world positions.</param>
public record Mesh(Rect Bounds, Fill[] Fills, Stroke[] Lines, int[] Starts, Label[] Labels)
{
    /// <summary>End marks the first vertex after each batch. Use Open for open paths. Omit for solid triangles.</summary>
    public (Shape Area, int End, bool Open)[] FillRings { get; init; } = [];

    /// <summary>Consecutive runs of the same priority and pattern, with exclusive fill and outline ends. Omit for unpatterned priority zero.</summary>
    public (int Priority, int FillEnd, int OutlineEnd, FillPattern? Pattern)[] AreaLayers { get; init; } = [];

    /// <summary>Area boundaries drawn after each priority's fills.</summary>
    public Stroke[] AreaOutlines { get; init; } = [];

    /// <summary>Built-in stroke groups. Starts also needs an offset per extra layer and a final end offset.</summary>
    public static readonly int Layers = Enum.GetValues<StrokeLayer>().Length;

    /// <summary>Convert a 0xRRGGBB color to the opaque packed format used by Fill and Stroke.</summary>
    public static uint Rgb(uint hex) => 0xff000000u | ((hex & 255) << 16) | (hex & 0xff00) | (hex >> 16);

    /// <summary>Build styled map geometry for one cell. Safe to call on worker threads from a custom BuildMesh callback.</summary>
    /// <param name="cell">The origin for local vertex positions.</param>
    /// <param name="features">Shapes assigned to this cell, including any that extend beyond its edges.</param>
    /// <param name="styleFor">Thread-safe style resolver for each shape.</param>
    /// <param name="extra">Additional layers, in the same sequence used by the stroke pass.</param>
    public static Mesh Build(
        Cell cell,
        Shape[] features,
        Func<Shape, FeatureStyle> styleFor,
        IReadOnlyList<MeshLayer>? extra = null
    )
    {
        var builder = new MeshBuilder(cell, features, extra?.Count ?? 0);
        foreach (
            var shape in features
                .OrderBy(s => s.AreaPriority)
                .ThenByDescending(s => s.Box.Width * s.Box.Height)
        )
            builder.AddFeature(shape, styleFor(shape));
        if (extra != null)
            builder.AddExtraLayers(cell, features, extra);
        return builder.Build();
    }

    sealed class MeshBuilder
    {
        // VectorMap's line fragment shader reads negative dash lengths as point types.
        const float VertexPattern = -1;
        const float TaggedPointPattern = -2;
        readonly Point origin;
        readonly List<Stroke>[] layers;
        Rect bounds;

        readonly List<(int Priority, int FillEnd, int OutlineEnd, FillPattern? Pattern)> areaLayers = new();
        readonly ImmutableArray<Stroke>.Builder areaOutlines;
        readonly ImmutableArray<Fill>.Builder fills;
        readonly ImmutableArray<(Shape, int, bool)>.Builder rings;
        readonly List<Label> labels = new();

        public MeshBuilder(Cell cell, Shape[] features, int extraCount)
        {
            var (areas, edges) = CountSimpleAreas(features);
            fills = ImmutableArray.CreateBuilder<Fill>(3 * (edges - 2 * areas));
            areaOutlines = ImmutableArray.CreateBuilder<Stroke>(edges);
            rings = ImmutableArray.CreateBuilder<(Shape, int, bool)>(areas);

            origin = cell.Origin;
            layers = Enumerable.Range(0, Layers + extraCount).Select(_ => new List<Stroke>()).ToArray();
            bounds = new(origin, new Size(Cell.Span, Cell.Span));
        }

        static (int Areas, int Edges) CountSimpleAreas(Shape[] features)
        {
            // A simple closed polygon with n edges has n - 2 triangles. The
            // builders can grow for multipart areas, tessellation and casings.
            int areas = 0;
            int edges = 0;
            foreach (var shape in features)
                if (shape.IsArea && shape is not MultipartShape && shape.Points.Length >= 4)
                {
                    areas++;
                    edges += shape.Points.Length - 1;
                }
            return (areas, edges);
        }

        public void AddFeature(Shape shape, FeatureStyle paint)
        {
            bounds = bounds.Union(shape.Box.Inflate(0.1));
            if (paint.Label is { Length: > 0 } name)
                labels.Add(
                    new(shape.Data.Key, Label.Anchor(shape), name, paint.Priority)
                    {
                        Marker = paint.Marker,
                        MarkerRadius = paint.Size / 2d,
                        Gap = paint.LabelGap,
                    }
                );
            if (shape.Points.Length == 1)
            {
                AddPoint(shape, paint);
                return;
            }
            if (shape is MultipartShape parts)
            {
                foreach (var ring in parts.Rings)
                    AddStrokes(ring, paint.Stroke, shape.IsArea);
                foreach (var path in parts.Paths)
                    AddStrokes(path, paint.Stroke, shape.IsArea);
            }
            else
                AddStrokes(shape.Points, paint.Stroke, shape.IsArea);

            if (!shape.IsArea)
                return;
            AddArea(shape, Rgb(paint.Fill), paint.BandPadding);
            RecordAreaLayer(shape.AreaPriority, paint.Pattern);
        }

        void AddPoint(Shape shape, FeatureStyle paint)
        {
            if (shape.HoverOnly)
                return;
            var point = shape.Points[0];
            if (shape.Data.Tags.Count == 0)
                Line(StrokeLayer.Vertex, point, point, paint.Size, paint.Point, VertexPattern);
            else
                Line(StrokeLayer.TaggedPoint, point, point, paint.Size, paint.Point, TaggedPointPattern);
        }

        void AddArea(Shape shape, uint color, double padding)
        {
            // A single shell has the same fast path whether it came from a way or relation.
            if (
                shape is not MultipartShape parts
                || parts is { Rings.Length: 1, Paths.IsEmpty: true, Inverted: false }
            )
            {
                Triangulate(shape.Points, origin, color, fills);
                rings.Add((shape, fills.Count, false));
                return;
            }
            if (parts.Inverted || !parts.Paths.IsEmpty)
                bounds = bounds.Union(shape.Box.Inflate(padding));
            if (!parts.Rings.IsEmpty)
            {
                var tess = new Tess();
                foreach (var ring in parts.Rings)
                    AddContour(tess, ring, origin);
                if (parts.Inverted)
                    AddBandBox(tess, shape.Box, padding);
                Emit(tess, WindingRule.EvenOdd, color, fills);
                rings.Add((shape, fills.Count, false));
            }
            if (parts.Paths.IsEmpty)
                return;

            // Union padded blocks to avoid double tinting at bends and joins.
            const int segments = 16;
            var coverage = new Tess();
            foreach (var path in parts.Paths)
                for (int i = 0; i < path.Length - 1; i += segments)
                    AddBandBox(
                        coverage,
                        Shape.Extent(path.Slice(i, Math.Min(segments + 1, path.Length - i))),
                        padding
                    );
            Emit(coverage, WindingRule.NonZero, color, fills);
            rings.Add((shape, fills.Count, true));
        }

        void AddBandBox(Tess tess, Rect extent, double padding)
        {
            var box = extent.Inflate(padding);
            AddContour(
                tess,
                [box.TopLeft, box.TopRight, box.BottomRight, box.BottomLeft, box.TopLeft],
                origin
            );
        }

        void AddStrokes(ImmutableArray<Point> points, PenStyle style, bool isArea)
        {
            var layer = ResolveLayer(style);
            float distance = 0;
            for (int i = 1; i < points.Length; i++)
            {
                if (style.Outer > 0)
                    Line(
                        StrokeLayer.Casing,
                        points[i - 1],
                        points[i],
                        style.Outer,
                        style.Casing,
                        areaStroke: isArea
                    );
                Line(layer, points[i - 1], points[i], style.Width, style.Color, style.Dash, distance, isArea);
                if (style.Dash > 0)
                    distance += (float)(points[i] - points[i - 1]).ToVector().Length;
            }
        }

        static StrokeLayer ResolveLayer(PenStyle style)
        {
            if (style.Outer == 0)
                return StrokeLayer.Outline;
            return style.Arterial ? StrokeLayer.Arterial : StrokeLayer.Road;
        }

        void RecordAreaLayer(int priority, FillPattern? pattern)
        {
            var layer = (priority, fills.Count, areaOutlines.Count, pattern);
            if (
                areaLayers.Count > 0
                && areaLayers[^1].Priority == priority
                && areaLayers[^1].Pattern == pattern
            )
                areaLayers[^1] = layer;
            else
                areaLayers.Add(layer);
        }

        void Line(
            StrokeLayer layer,
            Point a,
            Point b,
            float width,
            uint color,
            float dash = 0,
            float distance = 0,
            bool areaStroke = false
        )
        {
            a -= origin;
            b -= origin;
            var stroke = new Stroke(
                (float)a.X,
                (float)a.Y,
                (float)b.X,
                (float)b.Y,
                width,
                Rgb(color),
                dash,
                distance
            );
            if (areaStroke)
                areaOutlines.Add(stroke);
            else
                layers[(int)layer].Add(stroke);
        }

        public void AddExtraLayers(Cell cell, Shape[] features, IReadOnlyList<MeshLayer> extra)
        {
            for (int i = 0; i < extra.Count; i++)
                foreach (var line in extra[i].Build(cell, features))
                {
                    bounds = bounds.Union(new Rect(line.A, line.B).Normalize().Inflate(0.1));
                    Line((StrokeLayer)(Layers + i), line.A, line.B, line.Width, line.Color, line.Dash);
                }
        }

        // Drain transfers an exactly filled buffer without copying. No immutable
        // view of the array survives publication to the mesh.
        static T[] Finish<T>(ImmutableArray<T>.Builder buffer) =>
            System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsArray(buffer.DrainToImmutable())!;

        public Mesh Build()
        {
            var starts = new int[layers.Length + 1];
            for (int i = 0; i < layers.Length; i++)
                starts[i + 1] = starts[i] + layers[i].Count;
            var lines = new Stroke[starts[^1]];
            for (int i = 0; i < layers.Length; i++)
                layers[i].CopyTo(lines, starts[i]);
            return new(bounds, Finish(fills), lines, starts, labels.ToArray())
            {
                FillRings = Finish(rings),
                AreaOutlines = Finish(areaOutlines),
                AreaLayers = areaLayers.ToArray(),
            };
        }
    }

    static void Triangulate(
        ImmutableArray<Point> pts,
        Point origin,
        uint color,
        ImmutableArray<Fill>.Builder output
    )
    {
        int n = pts.Length - 1;
        bool pos = false;
        bool neg = false;
        for (int i = 0; i < n; i++)
        {
            var a = pts[(i + 1) % n] - pts[i];
            var b = pts[(i + 2) % n] - pts[(i + 1) % n];
            double cross = a.X * b.Y - a.Y * b.X;
            pos |= cross > 0;
            neg |= cross < 0;
            if (pos && neg)
                break;
        }
        void Vertex(Point p) => output.Add(new((float)(p.X - origin.X), (float)(p.Y - origin.Y), color));
        if (!pos || !neg)
        {
            for (int i = 2; i < n; i++)
            {
                Vertex(pts[0]);
                Vertex(pts[i - 1]);
                Vertex(pts[i]);
            }
            return;
        }
        var tess = new Tess();
        AddContour(tess, pts, origin);
        Emit(tess, WindingRule.EvenOdd, color, output);
    }

    static void AddContour(Tess tess, ImmutableArray<Point> pts, Point origin)
    {
        int n = pts.Length - 1;
        var ring = new ContourVertex[n];
        for (int i = 0; i < n; i++)
            ring[i].Position = new Vec3((float)(pts[i].X - origin.X), (float)(pts[i].Y - origin.Y), 0);
        tess.AddContour(ring);
    }

    static void Emit(Tess tess, WindingRule rule, uint color, ImmutableArray<Fill>.Builder output)
    {
        tess.Tessellate(rule, ElementType.Polygons, 3);
        for (int i = 0; i < tess.ElementCount * 3; i++)
        {
            var v = tess.Vertices[tess.Elements[i]].Position;
            output.Add(new(v.X, v.Y, color));
        }
    }
}
