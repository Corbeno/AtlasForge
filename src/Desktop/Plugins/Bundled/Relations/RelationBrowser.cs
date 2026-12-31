using Avalonia.Controls;
using static AtlasForge.Ui;

namespace AtlasForge;

internal sealed class RelationBrowser(Editor editor, string pluginId)
{
    internal static string Caption(Document doc, Key key)
    {
        var f = doc.Find(key);
        if (f == null)
            return $"{key} · Not loaded";
        var title = doc.Title(f);
        var type = f.Get("type");
        return $"{title} · {(type.Length > 0 ? type + " " : "")}{key.Id}";
    }

    internal void Open(bool add)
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
            .Select(k => (Key: k, Name: Caption(doc, k)))
            .ToArray();
        void Filter()
        {
            results.Children.Clear();
            var query = search.Text?.Trim() ?? "";
            foreach (
                var item in relations.Where(r => r.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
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
            var existing = relation.Members.Select(member => member.Ref).ToHashSet();
            if (selection.Any(k => k.Type != Kind.Way || existing.Contains(k)))
                throw new InvalidOperationException("Select ways that are not already in this multipolygon.");
            if (role == "")
            {
                var pending = relation with
                {
                    Members = relation.Members.AddRange(selection.Select(k => new Member(k, ""))),
                };
                if (Osm.InferMultipolygonRoles(doc, pending) is { } inferred)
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
