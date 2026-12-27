namespace AtlasForge;

/// <summary>Keep missing and conflicting values out of the draft until explicitly changed.</summary>
internal sealed class TagSelection
{
    internal sealed class Field(string first)
    {
        internal string? Common { get; private set; } = first;
        internal int Present { get; private set; }

        internal void Include(string value)
        {
            Present++;
            if (Common != value)
                Common = null;
        }

        internal string? Shared(int count) => Present == count ? Common : null;
    }

    internal readonly Dictionary<string, Field> Fields = new();
    internal readonly Feature[] Features;
    internal readonly string Summary;

    internal TagSelection(Document doc, IReadOnlyList<Key> keys)
    {
        Features = new Feature[keys.Count];
        var counts = new Dictionary<Kind, int>();
        for (int i = 0; i < keys.Count; i++)
        {
            var feature = doc.Find(keys[i]) ?? throw new InvalidOperationException("Selection changed.");
            Features[i] = feature;
            counts[feature.Key.Type] = counts.GetValueOrDefault(feature.Key.Type) + 1;
            foreach (var (key, value) in feature.Tags)
            {
                if (!Fields.TryGetValue(key, out var field))
                    Fields[key] = field = new(value);
                field.Include(value);
            }
        }
        Summary = string.Join(
            "   ·   ",
            counts
                .OrderBy(p => p.Key)
                .Select(p => $"{p.Value:N0} {p.Key.ToString().ToLowerInvariant()}{(p.Value == 1 ? "" : "s")}")
        );
    }

    // A null change is an explicit deletion. Omitted keys keep their per-feature values.
    internal void Commit(Document doc, IReadOnlyDictionary<string, string?> changes, string origin)
    {
        var batch = doc.BeginTransaction(origin);
        foreach (var feature in Features)
        {
            if (!ReferenceEquals(doc.Find(feature.Key), feature))
                throw new InvalidOperationException(
                    "A selected feature changed. Discard and review the selection."
                );
            Dictionary<string, string>? tags = null;
            foreach (var (key, value) in changes)
            {
                if (feature.Tags.GetValueOrDefault(key) == value)
                    continue;
                tags ??= new(feature.Tags);
                if (value == null)
                    tags.Remove(key);
                else
                    tags[key] = value;
            }
            if (tags != null)
                batch.Put(feature with { Tags = tags });
        }
        batch.Commit();
    }
}
