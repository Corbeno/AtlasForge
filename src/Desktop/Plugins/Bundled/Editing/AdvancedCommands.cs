using Avalonia.Input;
using K = Avalonia.Input.Key;

namespace AtlasForge;

public sealed partial class EditingPlugin
{
    void AdvancedCommands(PluginBuilder p)
    {
        void Register(
            string id,
            string label,
            K key,
            Func<IReadOnlyList<Key>, bool> matches,
            Action<FeatureEdit> stage,
            Func<IReadOnlyList<Key>, string>? question = null,
            bool relation = false
        )
        {
            var shortcut = new Shortcut(
                "editing." + id,
                "Geometry",
                label,
                ShortcutScope.Editing,
                [new(key, KeyModifiers.Control | KeyModifiers.Alt)]
            );
            p.CommandAsync(shortcut, async (e, token) =>
            {
                if (
                    !OwnsTool
                    || e.ActiveTool != Drawing.Select
                    || e.Camera.Overview
                    || transform != null
                    || Drag != null
                    || boxing
                    || !e.ApplyPendingEdits()
                )
                    return;
                var keys = e.Selection;
                if (!matches(keys))
                    return;
                var doc = e.Doc;
                var revision = doc.Revision;
                try
                {
                    var edit = new FeatureEdit(doc, keys);
                    stage(edit);
                    if (!edit.HasChanges)
                        return;
                    if (question != null && !await e.Ask(label, question(keys), "Apply"))
                        return;
                    if (
                        !token.IsCancellationRequested
                        && e.Doc == doc
                        && doc.Revision == revision
                        && e.Selection == keys
                        && e.ActiveTool == Drawing.Select
                    )
                        Save(edit);
                }
                catch (InvalidOperationException ex)
                {
                    await e.Alert(label, ex.Message);
                }
            });
            p.FeatureMenu(
                shortcut.Id,
                label,
                e =>
                {
                    if (transform != null || !matches(e.Selection))
                        return false;
                    try
                    {
                        var edit = new FeatureEdit(e.Doc, e.Selection, true);
                        stage(edit);
                        return edit.HasChanges;
                    }
                    catch (InvalidOperationException)
                    {
                        return false;
                    }
                },
                relation ? 81 : 76,
                group: relation ? "Relations" : "Geometry",
                section: relation ? "" : "advanced",
                groupIcon: relation ? "layers" : "area"
            );
        }
        static bool Pair(IReadOnlyList<Key> keys) => keys.Count == 2 && keys.All(k => k.Type == Kind.Way);
        Register(
            "replaceGeometry",
            "Replace geometry…",
            K.G,
            Pair,
            edit => edit.ReplaceGeometry(),
            keys =>
                $"Keep {keys[0]} and replace its geometry with {keys[1]}? The tags will be merged and {keys[1]} will be deleted."
        );
        Register(
            "replaceMembership",
            "Replace membership…",
            K.R,
            keys => keys.Count == 2 && keys[0].Type == keys[1].Type && keys[0].Type != Kind.Relation,
            edit => edit.ReplaceMembership(),
            keys =>
                $"Replace {keys[0]} with {keys[1]} in all loaded parent relations? Both objects will remain.",
            relation: true
        );
        Register(
            "splitObject",
            "Split object",
            K.X,
            keys => keys.Count is 2 or 3 && keys.Count(k => k.Type == Kind.Node) == 2,
            edit => edit.SplitObject()
        );
        Register(
            "updateMultipolygon",
            "Update multipolygon…",
            K.B,
            keys => keys.Count > 0 && keys.All(k => k.Type != Kind.Node),
            edit => edit.UpdateMultipolygon(),
            _ =>
                "Update the rings and their roles, and move area tags from closed outer ways to the multipolygon? Inner tags stay on their ways.",
            relation: true
        );
        Register(
            "subtractArea",
            "Subtract area…",
            K.D,
            Pair,
            edit => edit.OverlayArea(true),
            keys =>
                $"Remove the part of {keys[0]} covered by {keys[1]}? The second area will remain unchanged."
        );
        Register(
            "intersectArea",
            "Intersect areas…",
            K.I,
            Pair,
            edit => edit.OverlayArea(false),
            keys =>
                $"Keep only the part of {keys[0]} inside {keys[1]}? The second area will remain unchanged."
        );
    }
}
