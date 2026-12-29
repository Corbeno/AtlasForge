namespace AtlasForge;

public sealed partial class PluginBuilder
{
    internal readonly Dictionary<string, (int Order, Func<Feature, string?> Run)?> Titles = new();
    internal readonly Dictionary<string, (int Order, Func<Feature, bool?> Run)?> Areas = new();
    internal readonly Dictionary<string, (int Order, Func<Feature, int?> Run)?> AreaPriorities = new();

    /// <summary>Set drawing and picking priority for areas. Higher rule orders run first. Return null to defer.</summary>
    /// <param name="id">Unique rule ID. Reuse an ID to replace a rule.</param>
    /// <param name="order">Evaluation order, independent of the priority returned.</param>
    /// <param name="rule">Higher values draw above and pick before lower values. Unmatched areas use zero.</param>
    public void AreaPriority(string id, int order, Func<Feature, int?> rule) =>
        AreaPriorities[id] = (order, rule);

    internal readonly Dictionary<string, (int Order, Func<Document, Feature, Shape?> Run)?> Relations = new();

    /// <summary>Index derived geometry for relation picking and mesh workers. Read the document on the UI thread.
    /// Higher orders run first. Return null to defer. Rules run again when a member changes.</summary>
    public void RelationGeometry(string id, int order, Func<Document, Feature, Shape?> rule) =>
        Relations[id] = (order, rule);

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

internal sealed partial class PluginRegistry
{
    internal void BindRules(Document doc)
    {
        var relations = Resolve(p => p.Relations).OrderByDescending(x => x.Item.Order).ToArray();
        Shape? Relation(Feature feature)
        {
            foreach (var rule in relations)
            {
                Shape? result = null;
                if (
                    rule.Owner.Attempt("relation/" + rule.Id, () => result = rule.Item.Run(doc, feature))
                    && result != null
                )
                    return result;
            }
            return null;
        }
        doc.SetFeatureRules(
            Rule<bool?>(p => p.Areas, "geometry"),
            Rule<string?>(p => p.Titles, "title"),
            Rule<int?>(p => p.AreaPriorities, "areaPriority"),
            relations.Length == 0 ? null : Relation
        );
    }

    Func<Feature, T>? Rule<T>(
        Func<PluginBuilder, Dictionary<string, (int Order, Func<Feature, T> Run)?>> select,
        string kind
    )
    {
        var rules = Resolve(select).OrderByDescending(x => x.Item.Order).ToArray();
        if (rules.Length == 0)
            return null;
        return feature =>
        {
            foreach (var rule in rules)
            {
                T value = default!;
                if (
                    rule.Owner.Attempt(kind + "/" + rule.Id, () => value = rule.Item.Run(feature))
                    && value is not null
                )
                    return value;
            }
            return default!;
        };
    }
}

partial class Editor
{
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
