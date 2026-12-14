using System.Globalization;
using Avalonia;

namespace AtlasForge.Core;

// Coordinates in global Web Mercator pixels at zoom 16. Keep doubles until localizing each GPU batch.
public static class Mercator
{
    public static Vector ToVector(this Point p) => new(p.X, p.Y);

    public const double World = MapDefaults.TilePixels << MapDefaults.ReferenceZoom;

    public static Point Project(double lat, double lon) =>
        new(
            (lon + 180) * World / 360,
            (
                1
                - Math.Asinh(
                    Math.Tan(
                        Math.Clamp(lat, -MapDefaults.LatitudeLimit, MapDefaults.LatitudeLimit) * Math.PI / 180
                    )
                ) / Math.PI
            )
                * World
                / 2
        );

    public static double Lon(double x) => x * 360 / World - 180;

    public static double Lat(double y) => Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y / World))) * 180 / Math.PI;

    public static Point Clamp(Point p) =>
        new(Math.Clamp(p.X, 0, World - 0.00001), Math.Clamp(p.Y, 0, World - 0.00001));

    public static string Format(Point p) => FormattableString.Invariant($"{Lat(p.Y):F6}, {Lon(p.X):F6}");

    public static double Meters(Point p) =>
        MapDefaults.EarthCircumference / World * Math.Cos(Lat(p.Y) * Math.PI / 180);
}

public class Camera
{
    public const double EditingZoom = MapDefaults.EditingZoom;

    public bool UseTiles(bool localFile) => !localFile && Zoom < EditingZoom;

    public Point Center = Mercator.Project(0, 0);
    public double Zoom;
    public bool Overview;
    public double WorldZoom =>
        Math.Max(0, Math.Log2(Math.Min(Size.Width, Size.Height) / MapDefaults.TilePixels));

    public void Constrain()
    {
        if (Size.Width <= 0 || Size.Height <= 0)
            return;
        Zoom = Math.Clamp(Zoom, WorldZoom, MapDefaults.MaxZoom);
        double Axis(double v, double size)
        {
            double half = Math.Min(size / (2 * Scale), Mercator.World / 2);
            return Math.Clamp(v, half, Mercator.World - half);
        }
        Center = new(Axis(Center.X, Size.Width), Axis(Center.Y, Size.Height));
    }

    public Size Size;
    public double Scale => Math.Pow(2, Zoom - MapDefaults.ReferenceZoom);

    public Point Screen(Point w) => (w - Center) * Scale + new Point(Size.Width / 2, Size.Height / 2);

    public Point World(Point p) => Center + (p - new Point(Size.Width / 2, Size.Height / 2)) / Scale;

    public Rect View => new(World(default), World(new Point(Size.Width, Size.Height)));

    public void ZoomAt(Point p, double amount)
    {
        var before = World(p);
        Zoom = Math.Clamp(Zoom + amount, WorldZoom, MapDefaults.MaxZoom);
        Center = Mercator.Clamp(Center + (before - World(p)));
        Constrain();
    }
}
