using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

/// <summary>Commands for reshaping existing geometry.</summary>
public sealed class GeometryToolsPlugin : IAtlasPlugin
{
    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        static Shortcut GeometryAction(string id, string name, params Chord[] defaults) =>
            new("editing." + id, "Geometry", name, ShortcutScope.Editing, defaults);

        Shortcut Arc = GeometryAction("arc", "Circle arc", new Chord(K.C, KeyModifiers.Shift));
        Shortcut Distribute = GeometryAction(
            "distribute",
            "Distribute nodes",
            new Chord(K.B, KeyModifiers.Shift)
        );

        Shortcut Square = new("Square", "Geometry", "Square corners", ShortcutScope.Editing, [new(K.Q)]);

        Shortcut Straighten = new("Straighten", "Geometry", "Straighten", ShortcutScope.Editing, [new(K.S)]);

        Shortcut Circularize = new(
            "Circularize",
            "Geometry",
            "Circularize",
            ShortcutScope.Editing,
            [new(K.O)]
        );

        var actions = new SelectionCommands<GeometryEdit>(p, m => new(m.Document, m.Keys));
        actions.Add(
            Straighten,
            62,
            m =>
                m.Objects
                && (
                    m.Nodes == 0
                        ? m.Closed == 0 && (!m.Single || m.First.Nodes.Length > 2)
                        : m.Ways == 0 && (m.Nodes >= 3 || m.Single && m.HasVertex && !m.HasJunction)
                ),
            edit => edit.Reshape(ReshapeMode.Straighten)
        );
        actions.Add(
            Square,
            63,
            m => m.Objects && m.Nodes == 0 && (!m.Single || m.First.Nodes.Length >= 3),
            edit => edit.Reshape(ReshapeMode.Square),
            icon: "area",
            promote: e => e.Selection.Count == 1 && e.Doc.IsArea(e.Doc.Items[e.Selection[0]]) ? 25 : null
        );
        actions.Add(
            Circularize,
            64,
            m => m.Objects && m.Closed == m.Keys.Count,
            edit => edit.Reshape(ReshapeMode.Circularize)
        );
        actions.Add(
            Distribute,
            65,
            m =>
                m.Objects
                && (m.Single && !m.First.Closed && m.First.Nodes.Length > 2 || m.Nodes >= 3 && m.Ways == 0),
            edit => edit.Distribute()
        );
        actions.Add(
            Arc,
            68,
            m =>
                m.Objects
                && (m.Single && !m.First.Closed && m.First.Nodes.Length == 3 || m.Nodes == 3 && m.Ways == 0),
            edit => edit.Arc(),
            section: "construct"
        );
    }
}
