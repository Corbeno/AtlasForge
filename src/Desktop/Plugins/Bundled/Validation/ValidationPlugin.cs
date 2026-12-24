using Avalonia;

namespace AtlasForge;

/// <summary>Supplies the bundled OSM checks to the editor's validation panel.</summary>
public sealed class ValidationPlugin : IAtlasPlugin
{
    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        Func<Editor, OsmValidationPresets?>? presets = null;
        p.On(EditorEvent.Starting, editor =>
        {
            if (editor.HasDependency(p.Id, "presets"))
                presets = new ValidationCatalog().Capture;
        });
        p.ValidationRule("validation.osm", editor =>
            Rules(editor.IsLocal ? null : editor.DataSource?.CaptureCoverage(), presets?.Invoke(editor))
        );
    }

    internal static Func<Document, ValidationBatch> Rules(
        Func<Point, bool>? covered = null,
        OsmValidationPresets? presets = null
    ) =>
        doc =>
        {
            var validator = new OsmValidator(doc, covered, presets);
            return new ValidationBatch(Check)
            {
                IncludeAffected = (change, keys, include) => Nearby(doc, change, keys, include),
                Watch = f => f.Key.Type == Kind.Relation && f.Get("type") == "multipolygon",
            };

            IEnumerable<OsmIssue> Check(Feature feature)
            {
                foreach (var issue in validator.Validate(feature))
                    yield return issue;
                var island = validator.RoutingIsland(feature);
                if (island.Length == 0)
                    yield break;
                var label =
                    island.Length == 1 ? "This feature is" : $"This group of {island.Length} features is";
                yield return new OsmIssue(
                    island[0],
                    "Disconnected roads",
                    $"{label} disconnected from the loaded network. Check for missing connections.",
                    false
                )
                {
                    Related = island,
                };
            }
        };

    static void Nearby(Document doc, DocumentChange change, IReadOnlySet<Key> keys, Action<Key> include)
    {
        bool merge = change.Kind == ChangeKind.Merge;
        if (!merge)
            foreach (var edit in change.Edits)
                if (edit.Before is { Key.Type: Kind.Node } node && node.Position != edit.After?.Position)
                    NearbyPoints(node.Position);

        foreach (var key in keys.ToArray())
            if (key.Type == Kind.Node && doc.Index.Shapes.TryGetValue(key, out var n) && n.WayUses == 0)
                NearbyPoints(n.Data.Position);
        if (change.Bounds is { } bounds && (merge || keys.Any(k => k.Type == Kind.Way)))
        {
            var padding = 5 / Math.Min(Mercator.Meters(bounds.TopLeft), Mercator.Meters(bounds.BottomRight));
            foreach (var shape in doc.Index.Intersecting(bounds.Inflate(padding)))
                if (shape.Data.Key.Type == Kind.Way)
                    include(shape.Data.Key);
        }

        void NearbyPoints(Point point)
        {
            var radius = 0.2 / Mercator.Meters(point);
            foreach (var shape in doc.Index.Intersecting(new Rect(point, default(Size)).Inflate(radius)))
                if (shape.Data.Key.Type == Kind.Node && shape.WayUses == 0)
                    include(shape.Data.Key);
        }
    }
}
