namespace AtlasForge.Rendering;

internal static class VectorMetrics
{
    internal const int CullPadding = 12;
    internal const int ResidentPadding = 180;

    public static bool IsVisibleAtZoom(StrokeLayer layer, double zoom, bool nodes) =>
        layer switch
        {
            StrokeLayer.Vertex => nodes && zoom >= Camera.EditingZoom,
            StrokeLayer.TaggedPoint => zoom >= Camera.EditingZoom,
            StrokeLayer.Casing => zoom >= CasingZoom,
            _ => true,
        };

    public const double CasingZoom = 15;

    // In logical pixels, point widths are diameters and casing widths include the center stroke.
    public const int VertexWidth = 7;

    public const int SharedVertexWidth = 9;

    public const int PointWidth = 8;

    public const int AmenityWidth = 11;

    public const int MajorWidth = 8;

    public const int MajorCasing = 10;

    public const int LinkWidth = 5;

    public const int LinkCasing = 7;

    public const int PathWidth = 3;

    public const int PathCasing = 5;

    public const int PathDash = 6;

    // Width of the selectable fill inside an area, in logical pixels.
    public static double AreaInset(double zoom) => 24 + 10 * Math.Clamp(zoom - 19, 0, 4);

    // Allow two extra pixels for antialiasing.
    internal static readonly double BandPadding =
        (AreaInset(Camera.EditingZoom) + 2) / Math.Pow(2, Camera.EditingZoom - MapDefaults.ReferenceZoom);
}
