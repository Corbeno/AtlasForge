namespace AtlasForge.Rendering;

internal static class VectorMetrics
{
    internal const int CullPadding = 12;
    internal const int ResidentPadding = 180;

    /// <summary>Check whether the default line pass draws a layer at this zoom and vertex setting.</summary>
    public static bool IsVisibleAtZoom(StrokeLayer layer, double zoom, bool nodes) =>
        layer switch
        {
            StrokeLayer.Vertex => nodes && zoom >= Camera.EditingZoom,
            StrokeLayer.TaggedPoint => zoom >= Camera.EditingZoom,
            StrokeLayer.Casing => zoom >= CasingZoom,
            _ => true,
        };

    /// <summary>Minimum zoom for road edge strokes.</summary>
    public const double CasingZoom = 15;

    /// <summary>Diameter of an ordinary untagged vertex.</summary>
    public const int VertexWidth = 7;

    /// <summary>Diameter of a vertex shared by multiple parents.</summary>
    public const int SharedVertexWidth = 9;

    /// <summary>Default diameter for a tagged point.</summary>
    public const int PointWidth = 8;

    /// <summary>Diameter of an amenity or shop marker.</summary>
    public const int AmenityWidth = 11;

    /// <summary>Inner width of a major road.</summary>
    public const int MajorWidth = 8;

    /// <summary>Total width including the edges of a major road.</summary>
    public const int MajorCasing = 10;

    /// <summary>Inner width of a link road.</summary>
    public const int LinkWidth = 5;

    /// <summary>Total width including the edges of a link road.</summary>
    public const int LinkCasing = 7;

    /// <summary>Inner width of a path.</summary>
    public const int PathWidth = 3;

    /// <summary>Total width including the edges of a path.</summary>
    public const int PathCasing = 5;

    /// <summary>Dash length for paths.</summary>
    public const int PathDash = 6;

    /// <summary>Width of the selectable fill inside an area, in logical pixels.</summary>
    /// <param name="zoom">Current camera zoom, including fractional levels.</param>
    public static double AreaInset(double zoom) => 24 + 10 * Math.Clamp(zoom - 19, 0, 4);

    internal static readonly double BandPadding =
        (AreaInset(Camera.EditingZoom) + 2) / Math.Pow(2, Camera.EditingZoom - MapDefaults.ReferenceZoom);
}
