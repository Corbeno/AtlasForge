namespace AtlasForge.Core;

/// <summary>Shared units and limits for mapping, interaction and editing.</summary>
public static class MapDefaults
{
    /// <summary>Width and height in pixels of a standard raster tile.</summary>
    public const int TilePixels = 256;

    /// <summary>Zoom level used for all projected world coordinates.</summary>
    public const int ReferenceZoom = 16;

    /// <summary>Upper zoom limit applied by Camera.Constrain.</summary>
    public const int MaxZoom = 23;

    /// <summary>Maximum tag length used by the editor.</summary>
    public const int MaxTagLength = 255;

    /// <summary>Width of one spatial index cell in world units.</summary>
    public const int SpatialCellSize = 128;

    /// <summary>Number of smaller picking cells across one spatial cell.</summary>
    public const int PickGridScale = 8;

    /// <summary>Shapes spanning more picking cells are tested separately.</summary>
    public const int MaxPickCells = 128;

    /// <summary>Zoom at which live vector editing begins.</summary>
    public const double EditingZoom = 15.5;

    /// <summary>Initial close-up zoom for editing.</summary>
    public const double DetailZoom = 17.6;

    /// <summary>Zoom change per wheel step.</summary>
    public const double WheelStep = 0.45;

    /// <summary>Fraction of the available view used when fitting map data.</summary>
    public const double FitPaddingFactor = 0.86;

    /// <summary>Maximum zoom chosen when fitting map data.</summary>
    public const double MaxFitZoom = 20;

    /// <summary>Largest absolute latitude supported by Web Mercator, in degrees.</summary>
    public const double LatitudeLimit = 85.05112878;

    /// <summary>Equatorial circumference in meters used to estimate ground distances.</summary>
    public const double EarthCircumference = 40075016.686;
}
