using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

/// <summary>Polygon clipping, splitting and multipolygon updates.</summary>
public sealed class AreaToolsPlugin : IAtlasPlugin
{
    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        static Shortcut Command(string id, string name, K key) =>
            new(
                "editing." + id,
                "Geometry",
                name,
                ShortcutScope.Editing,
                [new(key, KeyModifiers.Control | KeyModifiers.Alt)]
            );
        static bool Areas(MenuSelection m) =>
            m.Keys.Count == 2
            && m.Areas == 2
            && !m.Document.Users(m.Keys[0]).Any(k => k.Type == Kind.Relation)
            && m.Document.Index.Shapes[m.Keys[0]].Box.Intersects(m.Document.Index.Shapes[m.Keys[1]].Box);
        static bool CommonRing(MenuSelection m)
        {
            if (m.Keys.Count is not (2 or 3) || m.Nodes != 2 || !m.HasVertex || !m.Complete)
                return false;
            var nodes = m.Keys.Where(k => k.Type == Kind.Node).ToArray();
            return m
                .Document.Users(nodes[0])
                .Any(key =>
                    key.Type == Kind.Way
                    && m.Document.Find(key) is { Closed: true } w
                    && w.Nodes.Contains(nodes[1].Id)
                );
        }
        var actions = new SelectionCommands<AreaEdit>(p, m => new(m.Document, m.Keys));
        actions.Add(
            Command("splitObject", "Split object", K.X),
            76,
            CommonRing,
            edit => edit.SplitObject(),
            section: "advanced"
        );
        actions.Add(
            Command("updateMultipolygon", "Update multipolygon…", K.B),
            81,
            m => m.Nodes == 0 && m.Relations <= 1 && m.HasMultipolygon,
            edit => edit.UpdateMultipolygon(),
            "Relations",
            groupIcon: "layers",
            confirm: _ =>
                "Update the rings and their roles, and move area tags from closed outer ways to the multipolygon? Inner tags stay on their ways.",
            unchanged: "Multipolygon is already up to date"
        );
        actions.AddAsync(
            Command("subtractArea", "Subtract area…", K.D),
            76,
            Areas,
            (edit, token) => edit.OverlayAreaAsync(true, token),
            section: "advanced",
            confirm: edit =>
                $"Remove the part of {edit.Keys[0]} covered by {edit.Keys[1]}? The second area will remain unchanged."
        );
        actions.AddAsync(
            Command("intersectArea", "Intersect areas…", K.I),
            76,
            Areas,
            (edit, token) => edit.OverlayAreaAsync(false, token),
            section: "advanced",
            confirm: edit =>
                $"Keep only the part of {edit.Keys[0]} inside {edit.Keys[1]}? The second area will remain unchanged."
        );
    }
}
