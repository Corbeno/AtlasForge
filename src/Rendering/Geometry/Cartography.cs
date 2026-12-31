namespace AtlasForge.Rendering;

// Native stroke equivalents of the iD road, rail and water palettes.
// See THIRD-PARTY.txt for the iD contributors' ISC notice.
/// <summary>Default drawing style for a way. Colors use 0xRRGGBB before Mesh.Rgb packing.</summary>
/// <param name="Color">Center line color.</param>
/// <param name="Width">Line width in logical pixels.</param>
/// <param name="Casing">Color of the wider stroke behind the line.</param>
/// <param name="Outer">Total width of the background stroke, or zero to omit it.</param>
/// <param name="Dash">Dash length in logical pixels. Zero gives a solid line.</param>
/// <param name="Arterial">Draw above ordinary roads.</param>
public readonly record struct PenStyle(
    uint Color,
    float Width,
    uint Casing = 0,
    float Outer = 0,
    float Dash = 0,
    bool Arterial = false
);

/// <summary>How a label shares its anchor with a symbol.</summary>
public enum LabelMarker
{
    /// <summary>Center the label at the anchor.</summary>
    None,

    /// <summary>Reserve space even if the label is hidden. Another layer draws the symbol.</summary>
    Existing,

    /// <summary>Reserve and draw a symbol only with an accepted label.</summary>
    Overlay,
}

/// <summary>Cartography for one shape. Colors are 0xRRGGBB. Null Label omits text.</summary>
public readonly record struct FeatureStyle(
    PenStyle Stroke,
    uint Fill,
    uint Point,
    float Size,
    string? Label,
    int Priority
)
{
    /// <summary>Optional repeating tile clipped to the same band as Fill.</summary>
    public FillPattern? Pattern { get; init; }

    /// <summary>Extra coverage in world units for open or inverted contours. Include the maximum band width and antialiasing.</summary>
    public double BandPadding { get; init; }

    /// <summary>Choose a symbol at the label anchor. Size gives its diameter in logical pixels.</summary>
    public LabelMarker Marker { get; init; }

    /// <summary>Space in logical pixels between the symbol and the label above it.</summary>
    public double LabelGap { get; init; }
}
