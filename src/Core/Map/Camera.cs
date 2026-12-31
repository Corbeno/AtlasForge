using Avalonia;

namespace AtlasForge.Core;

// Coordinates in global Web Mercator pixels at zoom 16. Keep doubles until localizing each GPU batch.
/// <summary>Convert between geographic degrees and world positions. World units are Web Mercator pixels at zoom 16. X increases east and Y increases south.</summary>
public static class Mercator
{
    /// <summary>Treat X and Y as a displacement without changing units.</summary>
    public static Vector ToVector(this Point p) => new(p.X, p.Y);

    /// <summary>Width and height of the projected world.</summary>
    public const double World = MapDefaults.TilePixels << MapDefaults.ReferenceZoom;

    /// <summary>Convert geographic degrees to a world position. Pass latitude first and longitude second. Latitude is clamped near the poles.</summary>
    /// <param name="lat">Latitude in degrees, positive north.</param>
    /// <param name="lon">Longitude in degrees, positive east.</param>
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

    /// <summary>Convert a world X coordinate to longitude in degrees.</summary>
    public static double Lon(double x) => x * 360 / World - 180;

    /// <summary>Convert a world Y coordinate to latitude in degrees.</summary>
    public static double Lat(double y) => Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y / World))) * 180 / Math.PI;

    /// <summary>Keep a world position inside the projected map.</summary>
    public static Point Clamp(Point p) =>
        new(Math.Clamp(p.X, 0, World - 0.00001), Math.Clamp(p.Y, 0, World - 0.00001));

    /// <summary>Format a world position as latitude and longitude in degrees with six decimal places.</summary>
    public static string Format(Point p) => FormattableString.Invariant($"{Lat(p.Y):F6}, {Lon(p.X):F6}");

    /// <summary>Approximate ground meters per world unit at this position. Divide by Camera.Scale for meters per logical pixel.</summary>
    public static double Meters(Point p) =>
        MapDefaults.EarthCircumference / World * Math.Cos(Lat(p.Y) * Math.PI / 180);
}

/// <summary>Converts between projected map positions and logical pixels on the map surface. Call Editor.View after changing the camera.</summary>
public class Camera
{
    /// <summary>Zoom at which live maps switch from overview tiles to editable features.</summary>
    public const double EditingZoom = MapDefaults.EditingZoom;

    /// <summary>World position shown at the middle of the surface.</summary>
    public Point Center = Mercator.Project(0, 0);

    /// <summary>Current zoom level. Adding one doubles the displayed scale.</summary>
    public double Zoom;

    /// <summary>True while the map shows the world overview. Let Editor.View update this flag.</summary>
    public bool Overview;

    /// <summary>Zoom level that fits the whole world inside the current surface.</summary>
    public double WorldZoom =>
        Math.Max(0, Math.Log2(Math.Min(Size.Width, Size.Height) / MapDefaults.TilePixels));

    /// <summary>Clamp the zoom and center to keep the view inside the world where possible.</summary>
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

    /// <summary>Surface size in logical pixels. The editor updates it on resize.</summary>
    public Size Size;

    /// <summary>Logical pixels per world unit at the current zoom.</summary>
    public double Scale => Math.Pow(2, Zoom - MapDefaults.ReferenceZoom);

    /// <summary>Convert a world position to logical pixels from the top left of the map surface.</summary>
    /// <param name="w">Absolute world position such as a node’s Position.</param>
    /// <returns>Surface coordinates in logical pixels. Points outside the view are not clipped.</returns>
    public Point Screen(Point w) => (w - Center) * Scale + new Point(Size.Width / 2, Size.Height / 2);

    /// <summary>Convert a map surface position in logical pixels to a world position.</summary>
    /// <param name="p">Logical pixels from the top left of the surface, for example editor.Mouse.</param>
    public Point World(Point p) => Center + (p - new Point(Size.Width / 2, Size.Height / 2)) / Scale;

    /// <summary>Visible rectangle in world coordinates.</summary>
    public Rect View => new(World(default), World(new Point(Size.Width, Size.Height)));

    /// <summary>Fit projected points into the unobstructed part of a map. Returns false for an empty list.</summary>
    /// <param name="points">Locations to keep visible. If none fit at minimum zoom, center on the point nearest the bounds center.</param>
    /// <param name="viewport">Visible area in logical pixels, for example Editor.MapViewport.</param>
    /// <param name="minZoom">Lowest zoom allowed by the operation.</param>
    /// <param name="maxZoom">Highest zoom allowed by the operation.</param>
    /// <param name="fraction">Fraction of the viewport to fill, between zero (exclusive) and one.</param>
    public bool Fit(
        IReadOnlyList<Point> points,
        Rect viewport,
        double minZoom,
        double maxZoom,
        double fraction
    )
    {
        if (points.Count == 0)
            return false;
        if (!(fraction > 0 && fraction <= 1))
            throw new ArgumentOutOfRangeException(nameof(fraction));
        var bounds = Shape.Extent(points);
        var scale = Math.Min(
            viewport.Width / Math.Max(1, bounds.Width),
            viewport.Height / Math.Max(1, bounds.Height)
        );
        Zoom = Math.Clamp(MapDefaults.ReferenceZoom + Math.Log2(scale * fraction), minZoom, maxZoom);
        var offset = (new Point(Size.Width / 2, Size.Height / 2) - viewport.Center) / Scale;
        Center = bounds.Center + offset;
        if (Zoom == minZoom)
        {
            var visible = new Rect(World(viewport.TopLeft), World(viewport.BottomRight));
            if (!points.Any(visible.Contains))
                Center = points.MinBy(p => (p - bounds.Center).ToVector().Length) + offset;
        }
        return true;
    }

    /// <summary>Change zoom while keeping the position under the pointer steady when possible.</summary>
    /// <param name="p">Anchor in logical pixels on the map surface.</param>
    /// <param name="amount">Zoom levels to add. Use a negative number to zoom out.</param>
    public void ZoomAt(Point p, double amount)
    {
        var before = World(p);
        Zoom = Math.Clamp(Zoom + amount, WorldZoom, MapDefaults.MaxZoom);
        Center = Mercator.Clamp(Center + (before - World(p)));
        Constrain();
    }
}
