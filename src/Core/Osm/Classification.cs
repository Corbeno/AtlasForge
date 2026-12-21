namespace AtlasForge.Core;

public static partial class Osm
{
    /// <summary>Classify a way using standard tags. Use Document.IsArea to include plugin rules.</summary>
    public static bool IsArea(Feature feature) =>
        feature.Closed
        && feature.Get("area") switch
        {
            "yes" => true,
            "no" => false,
            _ => feature.Get("natural") != "coastline"
                && !feature.Tags.Keys.Any(k =>
                    k is "highway" or "barrier" or "railway" or "waterway" or "route" or "power" or "boundary"
                ),
        };

    /// <summary>Check for a building or building part tag, excluding empty values and no.</summary>
    public static bool IsBuilding(Feature feature) =>
        feature.Get("building") is not ("" or "no") || feature.Get("building:part") is not ("" or "no");
}
