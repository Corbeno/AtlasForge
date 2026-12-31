using Avalonia.Controls;
using Avalonia.Media;
using static AtlasForge.Ui;

namespace AtlasForge;

public sealed partial class EditingPlugin
{
    Key? memberPreview;
    CancellationTokenSource? memberRequest;
    IFeatureLoader? Loader => editor.GetCapability<IFeatureLoader>(pluginId, "atlas.feature-loading");
    readonly Dictionary<Key, bool> memberExpansion = [];

    void Relations(PluginBuilder p)
    {
        p.Add(
            "editing.relations",
            UiSlot.ViewMenu,
            _ => Btn("Browse relations", () => BrowseRelations(false)),
            40
        );
        p.On(EditorEvent.DocumentReplaced, _ => memberExpansion.Clear());
        p.On(EditorEvent.InspectorClearing, _ =>
        {
            memberPreview = null;
            memberRequest?.Cancel();
        });
        p.On(EditorEvent.SourceChanged, _ => memberRequest?.Cancel());
        p.Command("editing.membership", _ => BrowseRelations(true));
        p.FeatureMenu(
            "editing.membership",
            "Add to relation…",
            e => e.Selection.Count > 0,
            80,
            "Relations",
            icon: "layers",
            groupIcon: "layers"
        );
        p.Inspector(
            "editing.members",
            "Relation",
            e => e.Selection.Count == 1 && e.Selected?.Type == Kind.Relation,
            e => Members(e.Doc.Items[e.Selected!.Value]),
            5
        );
        p.Inspector("editing.parents", "Relations", e => e.Selected != null, _ => ParentsPanel(), 30);
    }

    string Caption(Key key)
    {
        var f = editor.Doc.Find(key);
        if (f == null)
            return $"{key} · Not loaded";
        var title = editor.Doc.Title(f);
        var type = f.Get("type");
        return $"{title} · {(type.Length > 0 ? type + " " : "")}{key.Id}";
    }

    Control ParentsPanel()
    {
        if (editor.Selection.Count > 1)
            return Btn($"Add {editor.Selection.Count:N0} to relation…", () => BrowseRelations(true));
        var key = editor.Selected!.Value;
        var panel = Col(8, Section("Relations"));
        foreach (var parent in editor.Doc.Users(key).Where(k => k.Type == Kind.Relation))
        {
            var relation = editor.Doc.Items[parent];
            for (var i = 0; i < relation.Members.Length; i++)
                if (relation.Members[i].Ref == key)
                    panel.Children.Add(MemberRow(relation, i, true));
        }
        panel.Children.Add(Btn("Add to relation…", () => BrowseRelations(true)));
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
        if (relation.Get("type") == "")
            panel.Children.Add(Note("Add a type tag below to describe this relation."));
        if (missing > 0)
            panel.Children.Add(
                Note(
                    $"{missing} not loaded. "
                        + (
                            Loader != null
                                ? "With Live data on, click a missing member to load it and go there."
                                : "Their references are preserved."
                        )
                )
            );
        var guidance = Col(9);
        void RefreshGuidance(Feature updated)
        {
            relation = updated;
            guidance.Children.Clear();
            if (missing > 0 || relation.Get("type") is not ("multipolygon" or "boundary"))
                return;
            guidance.Children.Add(
                Note(
                    Osm.RelationRings(editor.Doc, relation).Length == 0
                        ? "No complete outline. Check for missing vertices, open outlines or incorrect roles."
                        : "Outer outlines enclose the area. Inner outlines cut holes."
                )
            );
            if (
                InferRoles(editor.Doc, relation) is { } corrected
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
                                && InferRoles(editor.Doc, current) is { } update
                            )
                                editor.Commit([update], update.Key, origin: pluginId);
                        },
                        tip: "Use nesting to assign all boundary roles in one undoable edit"
                    )
                );
            }
        }
        RefreshGuidance(relation);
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
        details.Children.Add(Note("To add members, select them on the map and choose Add to relation."));
        void Expand(bool open)
        {
            if (open && rows.Children.Count == 0)
                Show(0);
            details.IsVisible = open;
            arrow.RenderTransform = new RotateTransform(open ? 0 : -90);
            ToolTip.SetTip(toggle, open ? "Collapse members" : "Expand members");
        }
        Expand(memberExpansion.GetValueOrDefault(relation.Key, count <= 3));
        toggle.Click += (_, _) =>
        {
            memberExpansion[relation.Key] = !details.IsVisible;
            Expand(!details.IsVisible);
        };
        panel.Children.Add(Btn("Zoom to members", () => editor.Run(bindings.ZoomSelection.Id)));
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

    async Task VisitMember(Key target, bool parent, Button link)
    {
        if (!editor.ApplyPendingEdits())
            return;
        memberRequest?.Cancel();
        var doc = editor.Doc;
        bool Located() => Osm.Parts(doc, [target]).Any(f => doc.Index.Shapes.ContainsKey(f.Key));
        if (!parent && !Located() && target.Id > 0 && Loader is { } loader)
        {
            if (!editor.IsLocal && editor.DataSource?.Online == true)
            {
                if (!await LoadMember(loader, target, link))
                    return;
            }
            else if (doc.Find(target) == null)
            {
                await editor.Alert(
                    "Member not loaded",
                    "Turn on Live data to load this member from OpenStreetMap."
                );
                return;
            }
        }
        if (doc.Find(target) == null)
            return;
        editor.Select(target);
        if (parent)
            return;
        if (Located())
            ZoomToSelection(MapDefaults.MaxFitZoom);
        else
            await editor.Alert(
                "Location unavailable",
                $"{target} has no loaded geometry. Open one of its members to locate it."
            );
    }

    async Task<bool> LoadMember(IFeatureLoader loader, Key target, Button link)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(editor.DocumentLifetime);
        memberRequest = request;
        var content = link.Content;
        link.Content = $"Loading {target}…";
        link.IsEnabled = false;
        try
        {
            await loader.LoadAsync(target, request.Token);
            return !request.IsCancellationRequested && editor.ApplyPendingEdits();
        }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested && editor.DataSource?.Online == true)
                await editor.Alert(
                    $"Could not load {target}",
                    ex is OperationCanceledException ? "The request timed out. Try again." : ex.Message
                );
            return false;
        }
        finally
        {
            if (memberRequest == request)
                memberRequest = null;
            link.Content = content;
            link.IsEnabled = true;
        }
    }

    Control MemberRow(Feature relation, int index, bool parent, Action<Feature>? roleSaved = null)
    {
        var member = relation.Members[index];
        var target = parent ? relation.Key : member.Ref;
        var title = Caption(target);
        var link = Btn(
            (parent ? "" : $"{index + 1}. ") + (title.Length > 27 ? title[..25] + "…" : title),
            null,
            tip: editor.Doc.Find(target) == null
                ? $"Load {target} from OpenStreetMap and zoom to it"
                : $"{target} · {title}",
            flat: true
        );
        link.IsEnabled = editor.Doc.Find(target) != null || (target.Id > 0 && Loader != null);
        link.Click += async (_, _) => await VisitMember(target, parent, link);
        link.PointerEntered += (_, _) =>
        {
            memberPreview = target;
            editor.Surface.InvalidateVisual();
        };
        link.PointerExited += (_, _) =>
        {
            memberPreview = null;
            editor.Surface.InvalidateVisual();
        };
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

    void BrowseRelations(bool add)
    {
        if (!editor.ApplyPendingEdits())
            return;
        var doc = editor.Doc;
        var selection = editor.Selection.ToArray();
        var search = Field("Search by name, type or ID");
        var role = Field("Role (automatic for complete multipolygons)");
        role.MaxLength = Osm.MaxTagLength;
        var type = Field("New type, e.g. route or site");
        type.MaxLength = Osm.MaxTagLength;
        var results = Col(5);
        var body = Col(10, search);
        var dialog = new Window
        {
            Title = add ? $"Add {selection.Length} to relation" : "Browse relations",
            Background = Theme.Panel,
            Width = 430,
            Height = 520,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        void Choose(Key? key)
        {
            if (doc != editor.Doc || selection.Any(k => doc.Find(k) == null))
            {
                dialog.Close();
                return;
            }
            if (!add)
            {
                dialog.Close();
                editor.Select(key);
                return;
            }
            var value = type.Text?.Trim() ?? "";
            if (key == null && value == "")
            {
                type.Focus();
                return;
            }
            var relation = key is { } k
                ? doc.Find(k)
                : new Feature(new(Kind.Relation, doc.Allocate()), 0, default, [], new() { ["type"] = value });
            if (relation == null)
                return;
            try
            {
                var updated = AddMembers(doc, relation, selection, role.Text?.Trim() ?? "");
                dialog.Close();
                editor.Commit([updated], updated.Key, origin: pluginId);
            }
            catch (InvalidOperationException ex)
            {
                dialog.Close();
                _ = editor.Alert("Add to relation", ex.Message);
            }
        }
        if (add)
            body.Children.Add(role);
        body.Children.Add(new ScrollViewer { Content = results, Height = add ? 235 : 390 });
        if (add)
        {
            body.Children.Add(Section("New relation"));
            body.Children.Add(Columns("*,Auto", type, Btn("Create", () => Choose(null), accent: true)));
        }
        var relations = doc
            .Items.Keys.Where(k => k.Type == Kind.Relation)
            .Select(k => (Key: k, Name: Caption(k)))
            .ToArray();
        void Filter()
        {
            results.Children.Clear();
            foreach (
                var item in relations
                    .Where(r =>
                        r.Name.Contains(search.Text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)
                    )
                    .Take(51)
            )
            {
                if (results.Children.Count == 50)
                {
                    results.Children.Add(Note("Refine your search for more results."));
                    break;
                }
                results.Children.Add(Btn(item.Name, () => Choose(item.Key), tip: item.Name));
            }
            if (results.Children.Count == 0)
                results.Children.Add(Note("No matching relations in the loaded map."));
        }
        search.TextChanged += (_, _) => Filter();
        Filter();
        body.Margin = new(18);
        dialog.Content = body;
        _ = dialog.ShowDialog(editor);
    }

    internal static Feature? InferRoles(Document doc, Feature relation)
    {
        if (relation.Get("type") != "multipolygon" || relation.Members.Length == 0)
            return null;
        var rings = new List<Avalonia.Point[]>();
        foreach (var member in relation.Members)
        {
            if (
                !doc.Index.Shapes.TryGetValue(member.Ref, out var shape)
                || !shape.Data.Closed
                || shape.Points.Length < 4
            )
                return null;
            rings.Add(shape.Points.ToArray());
        }
        try
        {
            var roles = Osm.MultipolygonRoles(rings);
            return relation with
            {
                Members = [.. relation.Members.Select((m, i) => m with { Role = roles[i] })],
            };
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    internal static Feature AddMembers(Document doc, Feature relation, Key[] selection, string role)
    {
        var ancestors = new HashSet<Key>();
        var queue = new Queue<Key>();
        queue.Enqueue(relation.Key);
        while (queue.TryDequeue(out var key))
            if (ancestors.Add(key))
                foreach (var parent in doc.Users(key))
                    queue.Enqueue(parent);
        if (selection.Any(ancestors.Contains))
            throw new InvalidOperationException("A relation cannot contain itself, even indirectly.");
        if (relation.Get("type") == "multipolygon")
        {
            if (selection.Any(k => k.Type != Kind.Way || relation.Members.Any(m => m.Ref == k)))
                throw new InvalidOperationException("Select ways that are not already in this multipolygon.");
            if (role == "")
            {
                var pending = relation with
                {
                    Members = relation.Members.AddRange(selection.Select(k => new Member(k, ""))),
                };
                if (InferRoles(doc, pending) is { } inferred)
                    return relation with
                    {
                        Members = relation.Members.AddRange(inferred.Members[relation.Members.Length..]),
                    };
                role = "outer";
            }
            if (role is not ("inner" or "outer"))
                throw new InvalidOperationException("Use outer for an outline or inner for a hole.");
        }
        return relation with
        {
            Members = relation.Members.AddRange(selection.Select(k => new Member(k, role))),
        };
    }
}
