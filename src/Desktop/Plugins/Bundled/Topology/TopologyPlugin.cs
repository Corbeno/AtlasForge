using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

/// <summary>Commands for connecting and editing the topology of map features.</summary>
public sealed class TopologyPlugin : IAtlasPlugin
{
    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        static Shortcut GeometryAction(string id, string name, params Chord[] defaults) =>
            new("editing." + id, "Geometry", name, ShortcutScope.Editing, defaults);

        Shortcut Join = GeometryAction("join", "Join node to way", new Chord(K.J, KeyModifiers.Shift));
        Shortcut Project = GeometryAction(
            "project",
            "Move node onto way",
            new Chord(K.N, KeyModifiers.Shift)
        );
        Shortcut Detach = GeometryAction(
            "detach",
            "Disconnect node from way",
            new Chord(K.D, KeyModifiers.Shift)
        );
        Shortcut Intersections = GeometryAction(
            "intersections",
            "Add nodes at intersections",
            new Chord(K.I, KeyModifiers.Shift)
        );
        Shortcut Split = new("Split", "Geometry", "Split at vertices", ShortcutScope.Editing, [new(K.X)]);

        Shortcut Combine = new("Combine", "Geometry", "Combine", ShortcutScope.Editing, [new(K.C)]);

        Shortcut Disconnect = new(
            "Disconnect",
            "Geometry",
            "Disconnect shared vertices",
            ShortcutScope.Editing,
            [new(K.D)]
        );

        Shortcut Extract = new("Extract", "Geometry", "Extract point", ShortcutScope.Editing, [new(K.E)]);

        Shortcut ExtractOnly = new(
            "ExtractOnly",
            "Geometry",
            "Extract without relations",
            ShortcutScope.Editing,
            [new(K.E, KeyModifiers.Shift)]
        );

        Shortcut Reverse = new("Reverse", "Geometry", "Reverse direction", ShortcutScope.Editing, [new(K.V)]);

        var actions = new SelectionCommands<TopologyEdit>(p, m =>
            new(m.Document, m.Keys) { Radius = m.EdgeRadius }
        );
        var combine = p.Icon("topology.combine", GetType().Assembly, "AtlasForge.Icons.combine.svg");
        actions.Add(
            Split,
            22,
            m =>
                m.Objects
                && m.HasVertex
                && (
                    !m.Single
                    || m.ParentWays.Any(w =>
                        w.Closed || w.Nodes[0] != m.Keys[0].Id && w.Nodes[^1] != m.Keys[0].Id
                    )
                ),
            edit => edit.Split(),
            "",
            icon: "split"
        );
        actions.Add(
            Combine,
            23,
            m => m.Objects && !m.Single && (m.Ways < 2 || m.Closed == 0 || m.Areas == m.Ways),
            edit => edit.Combine(),
            "",
            icon: combine
        );
        // Join and Project share a segment search during menu layout.
        (Key Node, long Revision, double Radius, bool Found)? nearby = null;
        p.On(EditorEvent.DocumentReplaced, _ => nearby = null);
        bool CanConnect(MenuSelection m)
        {
            if (!m.Objects || m.Nodes == 0 || m.Ways > 1)
                return false;
            if (!m.Single)
                return true;
            if (
                nearby is { } previous
                && previous.Node == m.Keys[0]
                && previous.Revision == m.Revision
                && previous.Radius == m.EdgeRadius
            )
                return previous.Found;
            bool found = TopologyEdit.Segment(m.Document, m.First, m.EdgeRadius) != null;
            nearby = (m.Keys[0], m.Revision, m.EdgeRadius, found);
            return found;
        }
        actions.Add(Join, 28, CanConnect, edit => edit.Connect(false, edit.Radius), "", icon: "insert");
        actions.Add(Project, 29, CanConnect, edit => edit.Connect(true, edit.Radius), "", icon: "point");
        actions.Add(
            Detach,
            30,
            m =>
                m.Objects
                && m.HasVertex
                && (!m.HasJunction || m.Ways > 0)
                && (!m.Single || m.ParentWays.All(w => w.Nodes.Length > (w.Closed ? 4 : 2))),
            edit => edit.Detach(),
            "",
            icon: "split"
        );
        actions.AddAsync(
            Intersections,
            31,
            m => m.Objects && m.Ways > 1 && m.Nodes == 0,
            (edit, token) => edit.IntersectionsAsync(token),
            "",
            icon: "insert",
            confirm: edit =>
                $"Connect {edit.IntersectionCount} crossing(s)? Only continue if they meet at the same level. Check bridges, tunnels and different layers.",
            unchanged: "No missing intersections found"
        );
        static bool Reversible(MenuSelection m) =>
            m.Keys.All(k => k.Type != Kind.Node || TopologyEdit.CanReverse(m.Document.Items[k]));
        static bool Extractable(MenuSelection m) =>
            m.Keys.All(k => TopologyEdit.CanExtract(m.Document.Index.Shapes[k]));
        actions.Add(
            Reverse,
            71,
            m => m.Objects && !m.HasParents && Reversible(m),
            edit => edit.Reverse(),
            section: "topology"
        );
        actions.Add(
            Disconnect,
            72,
            m =>
                m.Objects
                && (
                    m.Nodes > 0
                        ? m.HasJunction
                        : m.Keys.Any(k =>
                            m.Document.Items[k].Nodes.Any(id => m.Document.IsJunction(Key.N(id)))
                        )
                ),
            edit => edit.Disconnect(),
            section: "topology",
            icon: "split",
            promote: e => e.Selection.All(k => k.Type == Kind.Node) ? 27 : null
        );
        actions.Add(
            Extract,
            73,
            m => m.Objects && Extractable(m),
            edit => edit.Extract(true),
            section: "topology"
        );
        actions.Add(
            ExtractOnly,
            74,
            m => m.Objects && Extractable(m) && m.HasParents,
            edit => edit.Extract(false),
            section: "topology"
        );
        actions.Add(
            GeometryAction(
                "replaceGeometry",
                "Replace geometry…",
                new Chord(K.G, KeyModifiers.Control | KeyModifiers.Alt)
            ),
            76,
            m =>
                m.Objects
                && m.Keys.Count == 2
                && m.Ways == 2
                && m.Closed != 1
                && !m.Document.Users(m.Keys[1]).Any(k => k.Type == Kind.Relation),
            edit => edit.ReplaceGeometry(),
            section: "advanced",
            confirm: edit =>
                $"Keep {edit.Keys[0]} and replace its geometry with {edit.Keys[1]}? The tags will be merged and {edit.Keys[1]} will be deleted."
        );
        actions.Add(
            GeometryAction(
                "replaceMembership",
                "Replace membership…",
                new Chord(K.R, KeyModifiers.Control | KeyModifiers.Alt)
            ),
            81,
            m =>
                m.Keys.Count == 2
                && m.Keys[0].Type == m.Keys[1].Type
                && m.Relations == 0
                && m.Document.Users(m.Keys[0]).Any(k => k.Type == Kind.Relation),
            edit => edit.ReplaceMembership(),
            "Relations",
            groupIcon: "layers",
            confirm: edit =>
                $"Replace {edit.Keys[0]} with {edit.Keys[1]} in all loaded parent relations? Both objects will remain."
        );
    }
}
