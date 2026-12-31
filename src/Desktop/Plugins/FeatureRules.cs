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
    /// <param name="workerSafe">True when a background import can call this rule without UI access.</param>
    public void AreaPriority(string id, int order, Func<Feature, int?> rule, bool workerSafe = false)
    {
        AreaPriorities[id] = (order, rule);
        RequiresUiForIndexing |= !workerSafe;
    }

    internal readonly Dictionary<string, (int Order, Func<Document, Feature, Shape?> Run)?> Relations = new();

    /// <summary>Index derived geometry on the document's owning thread. Set workerSafe only for UI-independent rules.
    /// Higher orders run first. Return null to defer. Rules run again when a member changes.</summary>
    public void RelationGeometry(
        string id,
        int order,
        Func<Document, Feature, Shape?> rule,
        bool workerSafe = false
    )
    {
        Relations[id] = (order, rule);
        RequiresUiForIndexing |= !workerSafe;
    }

    internal bool RequiresUiForIndexing { get; private set; }

    internal readonly Dictionary<string, MeshLayer?> MeshLayers = new();

    /// <summary>Supply a display title. Higher orders run first. Return null to try the next rule.</summary>
    public void FeatureTitle(string id, int order, Func<Feature, string?> rule) => Titles[id] = (order, rule);

    /// <summary>Classify a closed way as an area or line. Higher orders run first. Return null to defer.</summary>
    public void GeometryRule(string id, int order, Func<Feature, bool?> rule, bool workerSafe = false)
    {
        Areas[id] = (order, rule);
        RequiresUiForIndexing |= !workerSafe;
    }

    /// <summary>Add a thread-safe geometry generator to the vector stroke pass.</summary>
    public void MeshLayer(string id, MeshLayer layer) => MeshLayers[id] = layer;

    /// <summary>Suppress an earlier generator by ID.</summary>
    public void RemoveMeshLayer(string id) => MeshLayers[id] = null;
}

internal sealed partial class PluginRegistry
{
    internal bool CanIndexOnWorker =>
        active.All(p => !p.Plugin.RequiresUiForIndexing && p.Plugin.Titles.Count == 0);

    internal void BindRules(Document doc)
    {
        // Bind the document once so relation rules can use the same short-circuit
        // and fault handling as rules that only need the feature.
        var relations = Resolve(p => p.Relations)
            .Select(x => new FeatureRule<Shape?>(x.Owner, "relation/" + x.Id, x.Item.Order, feature =>
                x.Item.Run(doc, feature)
            ));
        doc.SetFeatureRules(
            Rule<bool?>(p => p.Areas, "geometry"),
            Rule<string?>(p => p.Titles, "title"),
            Rule<int?>(p => p.AreaPriorities, "areaPriority"),
            FirstMatch(relations)
        );
    }

    readonly record struct FeatureRule<T>(PluginEntry Owner, string Key, int Order, Func<Feature, T> Run);

    Func<Feature, T>? Rule<T>(
        Func<PluginBuilder, Dictionary<string, (int Order, Func<Feature, T> Run)?>> select,
        string kind
    ) =>
        FirstMatch(
            Resolve(select)
                .Select(x => new FeatureRule<T>(x.Owner, kind + "/" + x.Id, x.Item.Order, x.Item.Run))
        );

    static Func<Feature, T>? FirstMatch<T>(IEnumerable<FeatureRule<T>> source)
    {
        var rules = source.OrderByDescending(rule => rule.Order).ToArray();
        if (rules.Length == 0)
            return null;
        return feature =>
        {
            foreach (var rule in rules)
            {
                if (rule.Owner.Suspended(rule.Key))
                    continue;
                try
                {
                    if (rule.Run(feature) is { } value)
                        return value;
                }
                catch (Exception ex)
                {
                    rule.Owner.Fault(rule.Key, ex);
                }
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
