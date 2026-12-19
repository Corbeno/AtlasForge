namespace AtlasForge.Rendering;

// Width and casing width are in logical pixels. Dash length is zero for solid strokes.
/// <summary>Reusable default way styles. Widths are logical pixels and colors use 0xRRGGBB.</summary>
public static class StrokeStyles
{
    /// <summary>Create a dashed path with a center color and a wider background color.</summary>
    public static PenStyle Path(uint color, uint casing) =>
        new(color, RenderMetrics.PathWidth, casing, RenderMetrics.PathCasing, RenderMetrics.PathDash);

    /// <summary>Railway with a dashed center.</summary>
    public static PenStyle Rail => new(MapColors.Rail, 2, MapColors.RailCasing, 7, 10);

    /// <summary>Railway with a subway edge color.</summary>
    public static PenStyle Subway => Rail with { Casing = MapColors.SubwayCasing };

    /// <summary>Outline of a building.</summary>
    public static PenStyle Building => new(MapColors.BuildingOutline, 1.6f);

    /// <summary>Shoreline of a water area.</summary>
    public static PenStyle WaterArea => new(MapColors.Water, 2);

    /// <summary>Outline of a green area.</summary>
    public static PenStyle GreenArea => new(MapColors.GreenOutline, 1.7f);

    /// <summary>Fallback outline for other areas.</summary>
    public static PenStyle OtherArea => new(MapColors.AreaOutline, 1.4f);

    /// <summary>Residential street.</summary>
    public static PenStyle Residential => new(MapColors.Road, 8, MapColors.RoadCasing, 10);

    /// <summary>Unclassified road.</summary>
    public static PenStyle Unclassified => new(MapColors.Unclassified, 8, MapColors.RoadCasing, 10);

    /// <summary>Shared living street.</summary>
    public static PenStyle LivingStreet => new(MapColors.LivingStreet, 5, MapColors.Road, 7);

    /// <summary>Pedestrian street.</summary>
    public static PenStyle Pedestrian => new(MapColors.Road, 3.5f, MapColors.Footway, 7, 6);

    /// <summary>Private driveway.</summary>
    public static PenStyle Driveway => new(MapColors.Driveway, 4.25f, MapColors.ServiceCasing, 6.25f);

    /// <summary>Parking aisle.</summary>
    public static PenStyle ParkingAisle => new(MapColors.ParkingAisle, 5, MapColors.ServiceCasing, 7);

    /// <summary>Emergency access road.</summary>
    public static PenStyle EmergencyAccess => new(MapColors.EmergencyAccess, 5, MapColors.ServiceCasing, 7);

    /// <summary>Standard service road.</summary>
    public static PenStyle Service => new(MapColors.Road, 5, MapColors.ServiceCasing, 7);

    /// <summary>Fallback for other service roads.</summary>
    public static PenStyle OtherService => new(MapColors.Unclassified, 5, MapColors.ServiceCasing, 7);

    /// <summary>Vehicle track.</summary>
    public static PenStyle Track => new(MapColors.Track, 5, MapColors.TrackCasing, 7);

    /// <summary>Stairway.</summary>
    public static PenStyle Steps => new(MapColors.Steps, 3, MapColors.Road, 5, 3);

    /// <summary>Indoor corridor.</summary>
    public static PenStyle Corridor => new(MapColors.Road, 3, MapColors.CorridorCasing, 5, 2);

    /// <summary>Road under construction.</summary>
    public static PenStyle Construction => new(MapColors.Construction, 4, MapColors.ConstructionCasing, 6, 6);

    /// <summary>Fallback for other highway tags.</summary>
    public static PenStyle OtherHighway => new(MapColors.LivingStreet, 8, MapColors.RoadCasing, 10);

    /// <summary>Wide river line.</summary>
    public static PenStyle River => new(MapColors.Water, 8, MapColors.RoadCasing, 10);

    /// <summary>Narrow stream line.</summary>
    public static PenStyle Stream => new(MapColors.Water, 5, MapColors.RoadCasing, 7);

    /// <summary>Linear barrier.</summary>
    public static PenStyle Barrier => new(MapColors.Barrier, 1.6f);

    /// <summary>Way without tags.</summary>
    public static PenStyle UntaggedWay => new(MapColors.UntaggedWay, 3, MapColors.UntaggedCasing, 5);

    /// <summary>Fallback for other tagged ways.</summary>
    public static PenStyle OtherWay => new(MapColors.OtherWay, 1.6f);
}
