namespace AtlasForge.Rendering;

// See THIRD-PARTY.txt for the iD contributors’ ISC notice.
public static class Cartography
{
    internal static int? Priority(Feature feature) => Osm.IsBuilding(feature) ? 100 : null;

    static uint Land(Feature f)
    {
        if (Osm.IsBuilding(f))
            return MapColors.BuildingFill;
        if (Osm.IsWater(f) || f.Tags.ContainsKey("waterway"))
            return MapColors.WaterFill;
        if (Osm.IsVegetated(f) || f.Get("landuse") == "recreation_ground" || f.Tags.ContainsKey("leisure"))
            return MapColors.GreenFill;
        if (f.Get("amenity") == "parking")
            return MapColors.ParkingFill;
        if (f.Get("landuse") == "residential")
            return MapColors.ResidentialFill;
        return MapColors.AreaFill;
    }

    public static FeatureStyle Default(Shape s, FeatureStyle _)
    {
        var f = s.Data;
        bool vertex = f.Tags.Count == 0;
        var color =
            vertex ? (s.Shared ? MapColors.SharedVertex : MapColors.Vertex)
            : f.Get("natural") == "tree" ? MapColors.Tree
            : f.Tags.ContainsKey("amenity") ? MapColors.Amenity
            : MapColors.Point;
        var size =
            s.IsArea ? 10
            : vertex ? (s.Shared ? VectorMetrics.SharedVertexWidth : VectorMetrics.VertexWidth)
            : f.Tags.ContainsKey("amenity") || f.Tags.ContainsKey("shop") ? VectorMetrics.AmenityWidth
            : VectorMetrics.PointWidth;
        return new(
            s.Points.Length > 1 ? For(f, s.IsArea) : default,
            s.IsArea ? Land(f) : 0,
            color,
            size,
            f.Get("name"),
            f.Get("highway") != "" ? 0
                : s.IsArea ? 1
                : 2
        )
        {
            Pattern = s.IsArea ? MapPatterns.For(f) : null,
            BandPadding = VectorMetrics.BandPadding,
            Marker =
                s.IsArea ? LabelMarker.Overlay
                : f.Key.Type == Kind.Node ? LabelMarker.Existing
                : LabelMarker.None,
            LabelGap = 4,
        };
    }

    /// <summary>Pass Shape.IsArea to use the document's rules. Otherwise Osm.IsArea applies.</summary>
    public static PenStyle For(Feature f, bool? area = null)
    {
        if (area ?? Osm.IsArea(f))
        {
            if (Osm.IsBuilding(f))
                return StrokeStyles.Building;
            if (Osm.IsWater(f))
                return StrokeStyles.WaterArea;
            if (Osm.IsVegetated(f) || f.Tags.ContainsKey("leisure") || f.Tags.ContainsKey("landuse"))
                return StrokeStyles.GreenArea;
            return StrokeStyles.OtherArea;
        }
        var (h, link) = Osm.Highway(f);
        PenStyle Major(uint color) =>
            new(
                color,
                link ? VectorMetrics.LinkWidth : VectorMetrics.MajorWidth,
                MapColors.MajorCasing,
                link ? VectorMetrics.LinkCasing : VectorMetrics.MajorCasing,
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
                "path" or "cycleway" when Osm.IsSharedPath(f) => StrokeStyles.Path(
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
