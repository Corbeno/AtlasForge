using Avalonia.Controls;
using Avalonia.Media;
using static AtlasForge.Ui;

namespace AtlasForge;

/// <summary>Browse, inspect and edit relation membership independently of the active drawing tools.</summary>
public sealed class RelationsPlugin : IAtlasPlugin
{
    Editor editor = null!;
    string pluginId = null!;
    readonly MemberNavigator navigator = new();
    RelationBrowser browser = null!;
    Action? refreshMembers;
    readonly Dictionary<Key, bool> memberExpansion = [];

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        pluginId = p.Id;
        navigator.Configure(p);
        p.On(EditorEvent.Starting, e =>
        {
            editor = e;
            browser = new(e, pluginId);
        });
        p.Add(
            "relations.browse",
            UiSlot.ViewMenu,
            _ => Btn("Browse relations", () => browser.Open(false)),
            40
        );
        p.On(EditorEvent.DocumentReplaced, _ => memberExpansion.Clear());
        p.On(EditorEvent.InspectorClearing, _ => refreshMembers = null);
        p.OnDocumentChanged(
            (e, change) =>
            {
                if (refreshMembers != null && e.Selected is { } key && change.AffectedKeys.Contains(key))
                    refreshMembers();
            }
        );
        p.Command("relations.membership", _ => browser.Open(true));
        p.FeatureMenu(
            "relations.membership",
            "Add to relation…",
            e => e.Selection.Count > 0,
            80,
            "Relations",
            icon: "layers",
            groupIcon: "layers"
        );
        p.Inspector(
            "relations.members",
            "Relation",
            e => e.Selection.Count == 1 && e.Selected?.Type == Kind.Relation,
            e => Members(e.Doc.Items[e.Selected!.Value]),
            5
        );
        p.Inspector("relations.parents", "Relations", e => e.Selected != null, _ => ParentsPanel(), 30);
    }

    Control ParentsPanel()
    {
        if (editor.Selection.Count > 1)
            return Btn($"Add {editor.Selection.Count:N0} to relation…", () => browser.Open(true));
        var key = editor.Selected!.Value;
        var panel = Col(8, Section("Relations"));
        foreach (var parent in editor.Doc.Users(key).Where(k => k.Type == Kind.Relation))
        {
            var relation = editor.Doc.Items[parent];
            for (var i = 0; i < relation.Members.Length; i++)
                if (relation.Members[i].Ref == key)
                    panel.Children.Add(MemberRow(relation, i, true));
        }
        panel.Children.Add(Btn("Add to relation…", () => browser.Open(true)));
        return panel;
    }

    Control Members(Feature relation)
    {
        var count = relation.Members.Length;
        var missing = relation.Members.Count(m => editor.Doc.Find(m.Ref) == null);
        var arrow = Icon("chevron", Theme.Mint, 16);
        var toggle = Btn("", null, flat: true);
        var type = relation.Get("type");
        toggle.Content = Row(6, arrow, Section($"{(type == "" ? "Relation" : type)}  ·  {count} members"));
        var details = Col(9);
        var panel = Col(9, toggle, details);
        if (type == "")
            panel.Children.Add(Note("Add a type tag below to describe this relation."));
        var guidance = Col(9);
        if (missing > 0 || type is "multipolygon" or "boundary")
        {
            var note = Note($"{missing} not loaded.");
            note.IsVisible = missing > 0;
            panel.Children.Add(note);
            refreshMembers = () =>
            {
                if (editor.Doc.Find(relation.Key) is not { } current)
                    return;
                var remaining = current.Members.Count(m => editor.Doc.Find(m.Ref) == null);
                if (remaining != missing)
                {
                    missing = remaining;
                    note.IsVisible = missing > 0;
                    note.Text = $"{missing} not loaded.";
                    navigator.RefreshLinks();
                }
                RefreshGuidance(current);
            };
        }
        void RefreshGuidance(Feature updated)
        {
            relation = updated;
            guidance.Children.Clear();
            guidance.IsVisible = false;
            if (
                !details.IsVisible
                || missing > 0
                || relation.Get("type") is not ("multipolygon" or "boundary")
            )
                return;
            if (Osm.RelationRings(editor.Doc, relation).Length == 0)
                guidance.Children.Add(
                    Note("No complete outline. Check for missing vertices, open outlines or incorrect roles.")
                );
            if (
                Osm.InferMultipolygonRoles(editor.Doc, relation) is { } corrected
                && !relation.Members.SequenceEqual(corrected.Members)
            )
            {
                var outer = corrected.Members.Count(m => m.Role == "outer");
                guidance.Children.Add(
                    Btn(
                        $"Set {outer} outer and {count - outer} inner roles",
                        () =>
                        {
                            if (
                                editor.ApplyPendingEdits()
                                && editor.Doc.Find(relation.Key) is { } current
                                && Osm.InferMultipolygonRoles(editor.Doc, current) is { } update
                            )
                                editor.Commit([update], update.Key, origin: pluginId);
                        },
                        tip: "Use nesting to assign all boundary roles in one undoable edit"
                    )
                );
            }
            guidance.IsVisible = guidance.Children.Count > 0;
        }
        var rows = Col(9);
        var page = 0;
        const int size = 12;
        void Show(int start)
        {
            page = start;
            rows.Children.Clear();
            for (var i = page; i < Math.Min(page + size, count); i++)
                rows.Children.Add(MemberRow(relation, i, false, RefreshGuidance));
            if (count <= size)
                return;
            var back = Btn("Previous", () => Show(page - size));
            var next = Btn("Next", () => Show(page + size));
            back.IsEnabled = page > 0;
            next.IsEnabled = page + size < count;
            rows.Children.Add(Row(6, back, next));
        }
        details.Children.Add(rows);
        details.Children.Add(guidance);
        void Expand(bool open)
        {
            details.IsVisible = open;
            if (open)
            {
                if (rows.Children.Count == 0)
                    Show(0);
                RefreshGuidance(relation);
            }
            arrow.RenderTransform = new RotateTransform(open ? 0 : -90);
            ToolTip.SetTip(toggle, open ? "Collapse members" : "Expand members");
        }
        Expand(memberExpansion.GetValueOrDefault(relation.Key, count <= 3));
        toggle.Click += (_, _) =>
        {
            memberExpansion[relation.Key] = !details.IsVisible;
            Expand(!details.IsVisible);
        };
        panel.Children.Add(Btn("Zoom to members", () => navigator.ZoomTo(relation.Key, MapDefaults.MaxZoom)));
        var delete = Btn("Delete relation only", () => DeleteRelation(relation.Key));
        delete.IsEnabled = !editor.Doc.Users(relation.Key).Any();
        panel.Children.Add(delete);
        return panel;
    }

    async void DeleteRelation(Key key)
    {
        if (!editor.ApplyPendingEdits() || editor.Doc.Find(key) is not { } relation)
            return;
        var doc = editor.Doc;
        if (
            await editor.Ask(
                "Delete relation?",
                "This removes its tags and membership list. All member features stay on the map.",
                "Delete"
            )
            && doc == editor.Doc
            && doc.Find(key) == relation
            && !doc.Users(key).Any()
        )
            editor.Commit([], null, relation, pluginId);
    }

    Control MemberRow(Feature relation, int index, bool parent, Action<Feature>? roleSaved = null)
    {
        var member = relation.Members[index];
        var target = parent ? relation.Key : member.Ref;
        var link = navigator.Link(target, parent, index);
        var role = Field("Role", member.Role);
        role.MaxLength = Osm.MaxTagLength;
        var doc = editor.Doc;
        void Change(int offset, bool remove = false)
        {
            var saveRole = !remove && offset == 0;
            if (saveRole && role.Text == member.Role)
                return;
            if (
                editor.Doc != doc
                || !editor.ApplyPendingEdits()
                || doc.Find(relation.Key) is not { } current
                || current.Members.Length != relation.Members.Length
                || current.Members[index] != member
                || !current.Members.Select(m => m.Ref).SequenceEqual(relation.Members.Select(m => m.Ref))
            )
                return;
            var value = role.Text?.Trim() ?? "";
            if (!remove && current.Get("type") == "multipolygon" && value is not ("outer" or "inner"))
            {
                role.Text = member.Role;
                _ = editor.Alert("Member role", "Use outer for an outline or inner for a hole.");
                return;
            }
            if (saveRole)
            {
                role.Text = value;
                if (value == member.Role)
                    return;
                // Keep the rows alive so the control receiving focus can finish its click.
                var updated = member with { Role = value };
                doc.Commit(
                    [current with { Members = current.Members.SetItem(index, updated) }],
                    origin: pluginId
                );
                member = updated;
                editor.RefreshDocument();
                roleSaved?.Invoke(doc.Items[current.Key]);
                return;
            }
            var values = current.Members.RemoveAt(index);
            if (!remove)
                values = values.Insert(index + offset, member with { Role = value });
            if (!values.SequenceEqual(current.Members))
                editor.Commit([current with { Members = values }], editor.Selected, origin: pluginId);
        }
        role.LostFocus += (_, _) => Change(0);
        role.KeyDown += (_, args) =>
        {
            if (args.Key != Avalonia.Input.Key.Enter)
                return;
            args.Handled = true;
            Change(0);
        };
        var actions = Row(3);
        if (!parent)
        {
            var up = Btn("↑", () => Change(-1), tip: "Move up");
            var down = Btn("↓", () => Change(1), tip: "Move down");
            up.IsEnabled = index > 0;
            down.IsEnabled = index + 1 < relation.Members.Length;
            actions.Children.Add(up);
            actions.Children.Add(down);
        }
        var remove = Btn("×", () => Change(0, true), tip: "Remove membership only");
        remove.IsEnabled = relation.Members.Length > 1;
        actions.Children.Add(remove);
        return Col(3, link, Columns("*,Auto", role, actions));
    }
}
