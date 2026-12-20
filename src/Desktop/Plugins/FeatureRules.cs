namespace AtlasForge;

public sealed partial class PluginBuilder
{
    internal readonly Dictionary<string, (int Order, Func<Feature, string?> Run)?> Titles = new();
    internal readonly Dictionary<string, (int Order, Func<Feature, bool?> Run)?> Areas = new();
    internal readonly Dictionary<string, MeshLayer?> MeshLayers = new();

    /// <summary>Supply a display title. Higher orders run first. Return null to try the next rule.</summary>
    public void FeatureTitle(string id, int order, Func<Feature, string?> rule) => Titles[id] = (order, rule);

    /// <summary>Classify a closed way as an area or line. Higher orders run first. Return null to defer.</summary>
    public void GeometryRule(string id, int order, Func<Feature, bool?> rule) => Areas[id] = (order, rule);

    /// <summary>Add a thread-safe geometry generator to the vector stroke pass.</summary>
    public void MeshLayer(string id, MeshLayer layer) => MeshLayers[id] = layer;

    /// <summary>Suppress an earlier generator by ID.</summary>
    public void RemoveMeshLayer(string id) => MeshLayers[id] = null;
}

partial class Editor
{
    void BindRules()
    {
        var areas = plugins.Resolve(p => p.Areas).OrderByDescending(x => x.Item.Order).ToArray();
        var titles = plugins.Resolve(p => p.Titles).OrderByDescending(x => x.Item.Order).ToArray();
        Doc.SetFeatureRules(
            areas.Length == 0
                ? null
                : f =>
                {
                    foreach (var rule in areas)
                    {
                        bool? value = null;
                        if (
                            rule.Owner.Attempt("geometry/" + rule.Id, () => value = rule.Item.Run(f))
                            && value != null
                        )
                            return value;
                    }
                    return null;
                },
            f =>
            {
                foreach (var rule in titles)
                {
                    string? value = null;
                    if (
                        rule.Owner.Attempt("title/" + rule.Id, () => value = rule.Item.Run(f))
                        && value != null
                    )
                        return value;
                }
                return null;
            }
        );
    }

    /// <summary>Resolved additional geometry generators. Capture on Ready before building worker meshes.</summary>
    public IReadOnlyList<MeshLayer> MeshLayers =>
        plugins
            .Resolve(p => p.MeshLayers)
            .Select(x =>
                x.Item with
                {
                    Build = (cell, items) =>
                    {
                        MapLine[] lines = [];
                        x.Owner.Attempt("mesh/" + x.Id, () => lines = x.Item.Build(cell, items).ToArray());
                        return lines;
                    },
                }
            )
            .ToArray();
}
