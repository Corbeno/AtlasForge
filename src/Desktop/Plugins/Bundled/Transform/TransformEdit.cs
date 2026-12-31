using Avalonia;

namespace AtlasForge;

internal sealed class TransformEdit(MenuSelection selection)
    : SelectionEdit(selection.Document, selection.Keys)
{
    public void Scale(double factor) =>
        Transform(points =>
        {
            var center = Shape.Extent(points).Center;
            return points.Select(p => center + (p - center) * factor).ToArray();
        });

    public void Translate(Point delta) => Transform(points => points.Select(p => p + delta).ToArray());

    public void Reflect(bool longAxis) => Transform(points => Geometry.Reflect(points, longAxis));

    public void ApplyPreview(Feature[] nodes, Func<Point, Point> project) =>
        Position(nodes, nodes.Select(n => project(n.Position)).ToArray());

    public static Func<Point, Point> Projection(bool rotate, Point pivot, Point anchor, Point target)
    {
        if (!rotate)
        {
            var delta = target - anchor;
            return point => point + delta;
        }
        var angle = Geometry.Angle(target - pivot) - Geometry.Angle(anchor - pivot);
        var cos = Math.Cos(angle);
        var sin = Math.Sin(angle);
        return point =>
        {
            var v = point - pivot;
            return pivot + new Point(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos);
        };
    }
}
