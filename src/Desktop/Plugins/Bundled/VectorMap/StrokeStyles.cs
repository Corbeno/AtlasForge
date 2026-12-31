namespace AtlasForge.Rendering;

/// <summary>Default way strokes. Widths use logical pixels and colors use 0xRRGGBB.</summary>
public static class StrokeStyles
{
    public static PenStyle Path(uint color, uint casing) =>
        new(color, VectorMetrics.PathWidth, casing, VectorMetrics.PathCasing, VectorMetrics.PathDash);

    public static PenStyle Rail => new(MapColors.Rail, 2, MapColors.RailCasing, 7, 10);

    public static PenStyle Subway => Rail with { Casing = MapColors.SubwayCasing };

    public static PenStyle Building => new(MapColors.BuildingOutline, 1.6f);

    public static PenStyle WaterArea => new(MapColors.Water, 2);

    public static PenStyle GreenArea => new(MapColors.GreenOutline, 1.7f);

    public static PenStyle OtherArea => new(MapColors.AreaOutline, 1.4f);

    public static PenStyle Residential => new(MapColors.Road, 8, MapColors.RoadCasing, 10);

    public static PenStyle Unclassified => new(MapColors.Unclassified, 8, MapColors.RoadCasing, 10);

    public static PenStyle LivingStreet => new(MapColors.LivingStreet, 5, MapColors.Road, 7);

    public static PenStyle Pedestrian => new(MapColors.Road, 3.5f, MapColors.Footway, 7, 6);

    public static PenStyle Driveway => new(MapColors.Driveway, 4.25f, MapColors.ServiceCasing, 6.25f);

    public static PenStyle ParkingAisle => new(MapColors.ParkingAisle, 5, MapColors.ServiceCasing, 7);

    public static PenStyle EmergencyAccess => new(MapColors.EmergencyAccess, 5, MapColors.ServiceCasing, 7);

    public static PenStyle Service => new(MapColors.Road, 5, MapColors.ServiceCasing, 7);

    public static PenStyle OtherService => new(MapColors.Unclassified, 5, MapColors.ServiceCasing, 7);

    public static PenStyle Track => new(MapColors.Track, 5, MapColors.TrackCasing, 7);

    public static PenStyle Steps => new(MapColors.Steps, 3, MapColors.Road, 5, 3);

    public static PenStyle Corridor => new(MapColors.Road, 3, MapColors.CorridorCasing, 5, 2);

    public static PenStyle Construction => new(MapColors.Construction, 4, MapColors.ConstructionCasing, 6, 6);

    public static PenStyle OtherHighway => new(MapColors.LivingStreet, 8, MapColors.RoadCasing, 10);

    public static PenStyle River => new(MapColors.Water, 8, MapColors.RoadCasing, 10);

    public static PenStyle Stream => new(MapColors.Water, 5, MapColors.RoadCasing, 7);

    public static PenStyle Barrier => new(MapColors.Barrier, 1.6f);

    public static PenStyle UntaggedWay => new(MapColors.UntaggedWay, 3, MapColors.UntaggedCasing, 5);

    public static PenStyle OtherWay => new(MapColors.OtherWay, 1.6f);
}
