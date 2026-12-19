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
)
{
    /// <summary>Choose a line style from the feature's tags and area status.</summary>
    public static PenStyle For(Feature f)
    {
        if (f.Area)
        {
            if (f.Tags.ContainsKey("building") || f.Tags.ContainsKey("building:part"))
                return StrokeStyles.Building;
            if (f.Get("natural") == "water" || f.Tags.ContainsKey("water"))
                return StrokeStyles.WaterArea;
            if (f.Tags.ContainsKey("leisure") || f.Tags.ContainsKey("landuse"))
                return StrokeStyles.GreenArea;
            return StrokeStyles.OtherArea;
        }
        var h = f.Get("highway");
        bool link = h.EndsWith("_link", StringComparison.Ordinal);
        if (link)
            h = h[..^5];
        PenStyle Major(uint color) =>
            new(
                color,
                link ? RenderMetrics.LinkWidth : RenderMetrics.MajorWidth,
                MapColors.MajorCasing,
                link ? RenderMetrics.LinkCasing : RenderMetrics.MajorCasing,
                0,
                true
            );
        if (h.Length != 0)
            return h switch
            {
                "motorway" => Major(MapColors.Motorway),
                "trunk" => Major(MapColors.Trunk),
                "primary" => Major(MapColors.Primary),
                "secondary" => Major(MapColors.Secondary),
                "tertiary" => Major(MapColors.Tertiary),
                "residential" => StrokeStyles.Residential,
                "unclassified" => StrokeStyles.Unclassified,
                "living_street" => StrokeStyles.LivingStreet,
                "pedestrian" => StrokeStyles.Pedestrian,
                "service" => f.Get("service") switch
                {
                    "driveway" => StrokeStyles.Driveway,
                    "parking_aisle" => StrokeStyles.ParkingAisle,
                    "emergency_access" => StrokeStyles.EmergencyAccess,
                    "" => StrokeStyles.Service,
                    _ => StrokeStyles.OtherService,
                },
                "track" => StrokeStyles.Track,
                "footway" when f.Get("footway") == "crossing" => StrokeStyles.Path(
                    MapColors.Footway,
                    MapColors.Unclassified
                ),
                "footway" => StrokeStyles.Path(
                    f.Get("footway") == "sidewalk" ? MapColors.Sidewalk : MapColors.Footway,
                    MapColors.Road
                ),
                "path"
                or "cycleway"
                    when f.Get("foot") == "designated"
                        && (h == "cycleway" || f.Get("bicycle") == "designated") => StrokeStyles.Path(
                    MapColors.SharedPath,
                    MapColors.Road
                ),
                "cycleway" => StrokeStyles.Path(MapColors.Cycleway, MapColors.Road),
                "path" => StrokeStyles.Path(MapColors.Footway, MapColors.Unclassified),
                "bridleway" => StrokeStyles.Path(MapColors.Bridleway, MapColors.Road),
                "steps" => StrokeStyles.Steps,
                "corridor" => StrokeStyles.Corridor,
                "construction" or "proposed" => StrokeStyles.Construction,
                _ => StrokeStyles.OtherHighway,
            };
        if (f.Tags.ContainsKey("railway"))
            return f.Get("railway") == "subway" ? StrokeStyles.Subway : StrokeStyles.Rail;
        if (f.Tags.ContainsKey("waterway"))
            return f.Get("waterway") == "river" ? StrokeStyles.River : StrokeStyles.Stream;
        if (f.Tags.ContainsKey("barrier"))
            return StrokeStyles.Barrier;
        if (f.Tags.Count == 0)
            return StrokeStyles.UntaggedWay;
        return StrokeStyles.OtherWay;
    }
}
