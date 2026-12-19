namespace AtlasForge;

internal sealed class Change(Edit edit, Key? parent = null)
{
    public Key? Parent => parent;
    public Change[] NodeEdits { get; init; } = [];
    public Edit Edit => edit;
    public Feature Feature => edit.After ?? edit.Before!;
    public string Action =>
        edit.Before == null ? "Added"
        : edit.After == null ? "Deleted"
        : edit.Before.Position != edit.After.Position ? "Moved"
        : ReferenceEquals(edit.Before, edit.After) ? "Nodes edited"
        : "Modified";

    public void Revert(Document doc, string? origin = null)
    {
        var keys = new List<Key> { Feature.Key };
        foreach (var child in NodeEdits)
        {
            // A new vertex still needed by another feature must survive this group revert.
            var key = child.Feature.Key;
            if (child.Edit.Before == null && doc.Users(key).Any(parent => parent != Feature.Key))
                continue;
            keys.Add(key);
        }
        doc.Revert(keys, origin);
    }

    IEnumerable<(string Key, string? Old, string? New)> Tags()
    {
        var before = edit.Before?.Tags ?? Feature.Empty;
        var after = edit.After?.Tags ?? Feature.Empty;
        foreach (var key in before.Keys.Union(after.Keys).Order(StringComparer.Ordinal))
        {
            var old = before.GetValueOrDefault(key);
            var value = after.GetValueOrDefault(key);
            if (old != value)
                yield return (
                    TagText.Escape(key).Replace("=", "\\="),
                    old == null ? null : TagText.Escape(old),
                    value == null ? null : TagText.Escape(value)
                );
        }
    }

    public string Preview()
    {
        var tags = Tags()
            .Select(t =>
                t.Old == null ? $"+ {t.Key}={t.New}"
                : t.New == null ? $"- {t.Key}={t.Old}"
                : $"{t.Key}={t.Old} → {t.New}"
            )
            .ToArray();
        if (tags.Length > 0)
            return string.Join("   ·   ", tags);
        return Feature.Key.Type switch
        {
            Kind.Node => "",
            Kind.Way => $"{Feature.Nodes.Length} vertices",
            _ => $"{Feature.Members.Length} members",
        };
    }

    static string Geometry(Feature f) =>
        f.Key.Type switch
        {
            Kind.Way => "Nodes   " + string.Join(" → ", f.Nodes),
            _ => "Members   "
                + string.Join(" → ", (f.Members).Select(m => $"{m.Ref} ({TagText.Escape(m.Role)})")),
        };

    public IEnumerable<string> Lines()
    {
        var a = edit.Before;
        var b = edit.After;
        if (a != null && b != null && a.Version != b.Version)
        {
            yield return $"- Version {a.Version}";
            yield return $"+ Version {b.Version}";
        }
        if (Action == "Moved")
            yield return "Moved";
        if (
            Feature.Key.Type != Kind.Node
            && (
                a == null
                || b == null
                || !a.Nodes.AsSpan().SequenceEqual(b.Nodes.AsSpan())
                || !a.Members.AsSpan().SequenceEqual(b.Members.AsSpan())
            )
        )
        {
            if (a != null)
                yield return "- " + Geometry(a);
            if (b != null)
                yield return "+ " + Geometry(b);
        }
        foreach (var (key, old, value) in Tags())
        {
            if (old != null)
                yield return $"- {key}={old}";
            if (value != null)
                yield return $"+ {key}={value}";
        }
    }
}
