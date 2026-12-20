namespace AtlasForge.Rendering;

// See THIRD-PARTY.txt for the iD contributors’ ISC notice.
public static class Cartography
{
    static uint Land(Feature f)
    {
        if (f.Get("building") is not ("" or "no") || f.Tags.ContainsKey("building:part"))
            return MapColors.BuildingFill;
        if (f.Get("natural") == "water" || f.Tags.ContainsKey("water") || f.Tags.ContainsKey("waterway"))
            return MapColors.WaterFill;
        if (
            f.Get("natural") is "wood" or "grassland" or "scrub"
            || f.Get("landuse") is "grass" or "forest" or "meadow" or "recreation_ground"
            || f.Tags.ContainsKey("leisure")
        )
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
            vertex ? (s.Shared ? RenderMetrics.SharedVertexWidth : RenderMetrics.VertexWidth)
            : f.Tags.ContainsKey("amenity") || f.Tags.ContainsKey("shop") ? RenderMetrics.AmenityWidth
            : RenderMetrics.PointWidth;
        return new(
            s.Points.Length > 1 ? For(f, s.IsArea) : default,
            s.IsArea ? Land(f) : 0,
            color,
            size,
            f.Get("name"),
            f.Get("highway") != "" ? 0
                : s.IsArea ? 1
                : 2
        );
    }

    /// <summary>Choose a line style from the feature's tags and area status.</summary>
    public static PenStyle For(Feature f, bool? area = null)
    {
        if (area ?? f.Area)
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
