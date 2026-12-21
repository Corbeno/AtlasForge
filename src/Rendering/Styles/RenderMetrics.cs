namespace AtlasForge.Rendering;

/// <summary>Visibility thresholds and logical pixel sizes for the default renderer.</summary>
public static class RenderMetrics
{
    /// <summary>Check whether the default line pass draws a layer at this zoom and vertex setting.</summary>
    public static bool IsVisibleAtZoom(StrokeLayer layer, double zoom, bool nodes) =>
        layer switch
        {
            StrokeLayer.Vertex => nodes && zoom >= Camera.EditingZoom,
            StrokeLayer.TaggedPoint => zoom >= Camera.EditingZoom,
            StrokeLayer.Casing => zoom >= RenderMetrics.CasingZoom,
            _ => true,
        };

    /// <summary>Minimum zoom for labels with priority zero.</summary>
    public const double LabelZoom = 15;

    /// <summary>Extra zoom needed for each higher label priority number.</summary>
    public const double LabelPriorityStep = 1.2;

    /// <summary>Minimum zoom for road edge strokes.</summary>
    public const double CasingZoom = 15;

    /// <summary>Hide the overview continent labels at this zoom and above.</summary>
    public const double ContinentCutoff = 2.5;

    /// <summary>Distance in pixels the camera can pan before labels need a new layout.</summary>
    public const int LabelGuard = 190;

    /// <summary>Extra pixels beyond the safe area to search for label candidates.</summary>
    public const int LabelCoverage = 270;

    /// <summary>Skip names longer than this many characters.</summary>
    public const int LabelMaxChars = 42;

    /// <summary>Grid spacing in pixels for finding nearby labels.</summary>
    public const int LabelGrid = 512;

    /// <summary>Minimum spacing in pixels between repeated names.</summary>
    public const int LabelRepeatDistance = 480;

    /// <summary>Maximum measured label width used for overlap checks, before padding.</summary>
    public const int LabelMaxWidth = 480;

    /// <summary>Extra width in pixels reserved around label text.</summary>
    public const int LabelPadding = 32;

    /// <summary>Height in pixels reserved to prevent label overlap.</summary>
    public const int LabelHeight = 50;

    /// <summary>Target limit for cached formatted labels.</summary>
    public const int LabelCacheLimit = 1000;

    /// <summary>Extra pixels around the view when testing mesh visibility.</summary>
    public const int CullPadding = 12;

    /// <summary>Extra pixels around the view for retaining nearby resources.</summary>
    public const int ResidentPadding = 180;

    /// <summary>Target number of cached tile images. Visible images can exceed this limit.</summary>
    public const int TileCacheSize = 192;

    /// <summary>Delay in milliseconds for scheduling tile work.</summary>
    public const int TileScheduleMs = 105;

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
}
