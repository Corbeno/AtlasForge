using Avalonia;
using LibTessDotNet;

namespace AtlasForge.Rendering;

/// <summary>One triangle vertex. Group three consecutive vertices per triangle.</summary>
/// <param name="X">Horizontal distance from Cell.Origin in world units.</param>
/// <param name="Y">Vertical distance from Cell.Origin in world units.</param>
/// <param name="Color">Packed color from Mesh.Rgb.</param>
public readonly record struct Fill(float X, float Y, uint Color);

/// <summary>A line segment or point in one mesh cell.</summary>
/// <param name="X">Start X relative to Cell.Origin.</param>
/// <param name="Y">Start Y relative to Cell.Origin.</param>
/// <param name="X2">End X relative to Cell.Origin.</param>
/// <param name="Y2">End Y relative to Cell.Origin.</param>
/// <param name="Width">Line width or point diameter in logical pixels.</param>
/// <param name="Color">Packed color from Mesh.Rgb.</param>
/// <param name="Dash">Dash length in pixels, zero for solid, -1 for a vertex or -2 for a tagged point.</param>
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
    /// <summary>Choose the center of a point or area, or the halfway point along a line.</summary>
    public static Point Anchor(Shape shape)
    {
        if (shape.Points.Length == 1 || shape.Data.Area)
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

// Declaration order is the painter's order used by the stroke pass.
/// <summary>Groups of strokes in drawing order. Use these values to index Mesh.Starts.</summary>
public enum StrokeLayer
{
    /// <summary>Shape outlines and lines without a wider background stroke.</summary>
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

/// <summary>Drawing data for one map cell. Treat the arrays as read-only once published.</summary>
/// <param name="Bounds">World rectangle covering the geometry, which may extend beyond the cell.</param>
/// <param name="Fills">Triangle vertices relative to the cell origin.</param>
/// <param name="Lines">Segments and points grouped in StrokeLayer order.</param>
/// <param name="Starts">Offsets into Lines. Layer i uses Starts[i] through Starts[i+1] exclusive. End with Lines.Length.</param>
/// <param name="Labels">Label candidates with absolute world positions.</param>
public record Mesh(Rect Bounds, Fill[] Fills, Stroke[] Lines, int[] Starts, Label[] Labels)
{
    /// <summary>Number of stroke groups. Allocate Layers + 1 offsets in Starts.</summary>
    public static readonly int Layers = Enum.GetValues<StrokeLayer>().Length;

    /// <summary>Convert a 0xRRGGBB color to the opaque packed format used by Fill and Stroke.</summary>
    public static uint Rgb(uint hex) => 0xff000000u | ((hex & 255) << 16) | (hex & 0xff00) | (hex >> 16);

    static uint Land(Feature f)
    {
        if (f.Get("building") is not ("" or "no") || f.Tags.ContainsKey("building:part"))
            return MapColors.BuildingFill;
        if (f.Get("natural") == "water" || f.Tags.ContainsKey("water") || f.Tags.ContainsKey("waterway"))
            return MapColors.WaterFill;
        if (
            f.Get("natural") is "wood" or "grassland" or "scrub"
            || f.Get("landuse") is "grass" or "forest" or "meadow" or "recreation_ground"
            || f.Tags.ContainsKey("leisure")
        )
            return MapColors.GreenFill;
        if (f.Get("amenity") == "parking")
            return MapColors.ParkingFill;
        if (f.Get("landuse") == "residential")
            return MapColors.ResidentialFill;
        return MapColors.AreaFill;
    }

    /// <summary>Build the default map geometry for one cell. Safe to call on worker threads from a custom BuildMesh callback.</summary>
    /// <param name="cell">The origin for local vertex positions.</param>
    /// <param name="features">Shapes assigned to this cell, including any that extend beyond its edges.</param>
    public static Mesh Build(Cell cell, Shape[] features)
    {
        var origin = cell.Origin;
        var layers = Enumerable.Range(0, Layers).Select(_ => new List<Stroke>()).ToArray();
        List<Fill> fills = new();
        List<Label> labels = new();
        Rect bounds = new(origin, new Size(Cell.Span, Cell.Span));
        void Line(
            StrokeLayer layer,
            Point a,
            Point b,
            float width,
            uint color,
            float dash = 0,
            float distance = 0
        )
        {
            a -= origin;
            b -= origin;
            layers[(int)layer]
                .Add(new((float)a.X, (float)a.Y, (float)b.X, (float)b.Y, width, Rgb(color), dash, distance));
        }
        foreach (var s in features.OrderByDescending(s => s.Box.Width * s.Box.Height))
        {
            var f = s.Data;
            var pts = s.Points;
            var highway = f.Get("highway");
            bounds = bounds.Union(s.Box.Inflate(0.1));
            if (f.Get("name") is { Length: > 0 } name)
                labels.Add(
                    new(
                        f.Key,
                        Label.Anchor(s),
                        name,
                        highway != "" ? 0
                            : f.Area ? 1
                            : 2
                    )
                );
            if (pts.Length == 1)
            {
                if (f.Tags.Count == 0)
                    Line(
                        StrokeLayer.Vertex,
                        pts[0],
                        pts[0],
                        s.Shared ? RenderMetrics.SharedVertexWidth : RenderMetrics.VertexWidth,
                        s.Shared ? MapColors.SharedVertex : MapColors.Vertex,
                        -1
                    );
                else
                {
                    Line(
                        StrokeLayer.TaggedPoint,
                        pts[0],
                        pts[0],
                        f.Tags.ContainsKey("amenity") || f.Tags.ContainsKey("shop")
                            ? RenderMetrics.AmenityWidth
                            : RenderMetrics.PointWidth,
                        f.Get("natural") == "tree" ? MapColors.Tree
                            : f.Tags.ContainsKey("amenity") ? MapColors.Amenity
                            : MapColors.Point,
                        -2
                    );
                }
                continue;
            }
            if (f.Area)
                Triangulate(pts, origin, Rgb(Land(f)), fills);
            var style = PenStyle.For(f);
            float distance = 0;
            for (int i = 1; i < pts.Length; i++)
            {
                if (style.Outer > 0)
                    Line(StrokeLayer.Casing, pts[i - 1], pts[i], style.Outer, style.Casing);
                Line(
                    style.Outer == 0 ? StrokeLayer.Outline
                        : style.Arterial ? StrokeLayer.Arterial
                        : StrokeLayer.Road,
                    pts[i - 1],
                    pts[i],
                    style.Width,
                    style.Color,
                    style.Dash,
                    distance
                );
                if (style.Dash > 0)
                    distance += (float)(pts[i] - pts[i - 1]).ToVector().Length;
            }
        }
        var starts = new int[Layers + 1];
        for (int i = 0; i < Layers; i++)
            starts[i + 1] = starts[i] + layers[i].Count;
        var lines = new Stroke[starts[^1]];
        for (int i = 0; i < Layers; i++)
            layers[i].CopyTo(lines, starts[i]);
        return new(bounds, fills.ToArray(), lines, starts, labels.ToArray());
    }

    static void Triangulate(
        System.Collections.Immutable.ImmutableArray<Point> pts,
        Point origin,
        uint color,
        List<Fill> output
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
        var ring = new ContourVertex[n];
        for (int i = 0; i < n; i++)
            ring[i].Position = new Vec3((float)(pts[i].X - origin.X), (float)(pts[i].Y - origin.Y), 0);
        var tess = new Tess();
        tess.AddContour(ring);
        tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 3);
        for (int i = 0; i < tess.ElementCount * 3; i++)
        {
            var v = tess.Vertices[tess.Elements[i]].Position;
            output.Add(new(v.X, v.Y, color));
        }
    }
}
