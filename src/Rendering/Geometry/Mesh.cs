using Avalonia;
using LibTessDotNet;

namespace AtlasForge.Rendering;

public readonly record struct Fill(float X, float Y, uint Color);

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

public record Label(Key Key, Point Position, string Text, int Priority)
{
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
internal enum StrokeLayer
{
    Outline,
    Casing,
    Road,
    Arterial,
    Vertex,
    TaggedPoint,
}

public record Mesh(Rect Bounds, Fill[] Fills, Stroke[] Lines, int[] Starts, Label[] Labels)
{
    public static readonly int Layers = Enum.GetValues<StrokeLayer>().Length;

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

    static void Triangulate(Point[] pts, Point origin, uint color, List<Fill> output)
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
