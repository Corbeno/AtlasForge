namespace AtlasForge;

internal sealed class ValidationResults
{
    readonly Dictionary<Key, List<OsmIssue>> byObject = [];

    // A checked object can be silent until a download supplies the rest of its geometry.
    readonly HashSet<Key> watched = [];
    readonly Dictionary<string, IssueGroup> groups = new(StringComparer.Ordinal);
    static readonly IComparer<OsmIssue> Order = Comparer<OsmIssue>.Create(
        (a, b) =>
        {
            int order = b.Error.CompareTo(a.Error);
            if (order == 0)
                order = a.Key.Type.CompareTo(b.Key.Type);
            if (order == 0)
                order = a.Key.Id.CompareTo(b.Key.Id);
            return order != 0 ? order : string.CompareOrdinal(a.Message, b.Message);
        }
    );

    // Virtualized lists need indexed access. Only materialize expanded groups and reuse unchanged rows.
    internal sealed class IssueGroup : SortedSet<OsmIssue>
    {
        OsmIssue[]? rows;

        public IssueGroup()
            : base(Order) { }

        public OsmIssue[] Rows => rows ??= this.ToArray();

        public void InvalidateRows() => rows = null;
    }

    public IEnumerable<IssueGroup> Groups =>
        groups
            .Values.OrderByDescending(group => group.Min!.Error)
            .ThenBy(group => group.Min!.Category, StringComparer.Ordinal);
    public IEnumerable<OsmIssue> Issues => Groups.SelectMany(group => group);
    public int Count { get; private set; }
    public int Errors { get; private set; }

    public bool Incomplete { get; private set; }

    // A member edit can invalidate a finding attached to a different object.
    readonly Dictionary<Key, HashSet<Key>> related = [];

    void Remove(Key key)
    {
        watched.Remove(key);
        if (!byObject.Remove(key, out var old))
            return;
        foreach (var issue in old)
        {
            if (issue.Related is { } members)
                foreach (var member in members)
                    if (
                        related.TryGetValue(member, out var owners)
                        && owners.Remove(key)
                        && owners.Count == 0
                    )
                        related.Remove(member);
            var group = groups[issue.Category];
            group.Remove(issue);
            group.InvalidateRows();
            if (group.Count == 0)
                groups.Remove(issue.Category);
            Count--;
            if (issue.Error)
                Errors--;
        }
    }

    void Add(OsmIssue issue)
    {
        if (!groups.TryGetValue(issue.Category, out var group))
            groups.Add(issue.Category, group = new());
        if (!group.Add(issue))
            return;
        group.InvalidateRows();
        Count++;
        if (!byObject.TryGetValue(issue.Key, out var found))
            byObject.Add(issue.Key, found = []);
        found.Add(issue);
        if (issue.Related is { } members)
            foreach (var member in members)
            {
                if (!related.TryGetValue(member, out var owners))
                    related.Add(member, owners = []);
                owners.Add(issue.Key);
            }
        if (issue.Error)
            Errors++;
    }

    void Check(ValidationBatch[] checks, Feature feature)
    {
        foreach (var batch in checks)
        {
            if (batch.Failed)
                continue;
            try
            {
                if (batch.Watch?.Invoke(feature) == true)
                    watched.Add(feature.Key);
                foreach (var issue in batch.Check(feature))
                    Add(issue);
            }
            catch (Exception ex)
            {
                batch.Fail(ex);
            }
        }
    }

    public Key[] Selection(OsmIssue issue) => issue.Related ?? [issue.Key];

    public bool Update(Document doc, DocumentChange change, params Func<Document, ValidationBatch>[] rules)
    {
        if (rules.Length == 0)
            return false;
        bool merge = change.Kind == ChangeKind.Merge;
        if (merge && Count == 0 && watched.Count == 0)
            return false;
        var checks = rules.Select(begin => begin(doc)).ToArray();
        var keys = new HashSet<Key>();
        foreach (var edit in change.Edits)
        {
            var key = (edit.After ?? edit.Before!).Key;
            if (!merge)
                keys.Add(key);
            Parents(key);
            IncludeParts(edit.Before);
            IncludeParts(edit.After);
        }
        foreach (var batch in checks)
        {
            try
            {
                batch.IncludeAffected?.Invoke(change, keys, Include);
            }
            catch (Exception ex)
            {
                batch.Fail(ex);
            }
        }

        // Expand linked issue groups before deleting their reverse links.
        if (related.Count != 0)
        {
            var pending = new Queue<Key>(keys);
            var expanded = new HashSet<Key>();
            while (pending.TryDequeue(out var key))
                if (related.TryGetValue(key, out var owners))
                    foreach (var owner in owners)
                    {
                        if (!expanded.Add(owner))
                            continue;
                        if (keys.Add(owner))
                            pending.Enqueue(owner);
                        foreach (var issue in byObject[owner])
                            if (issue.Related is { } members)
                                foreach (var member in members)
                                    if (keys.Add(member))
                                        pending.Enqueue(member);
                    }
        }
        foreach (var key in keys)
            Remove(key);
        foreach (var key in keys)
            if (doc.Find(key) is { } feature)
                Check(checks, feature);
        Incomplete |= checks.Any(batch => batch.Failed);
        return keys.Count > 0 || Incomplete;

        void Include(Key key)
        {
            if (!merge || byObject.ContainsKey(key) || related.ContainsKey(key) || watched.Contains(key))
                keys.Add(key);
        }

        void Parents(Key key)
        {
            foreach (var parent in doc.Users(key))
            {
                Include(parent);
                if (parent.Type == Kind.Way)
                    foreach (var relation in doc.Users(parent))
                        Include(relation);
            }
        }

        void IncludeParts(Feature? feature)
        {
            if (feature == null)
                return;
            foreach (var id in feature.Nodes)
            {
                Include(Key.N(id));
                Parents(Key.N(id));
            }
            foreach (var member in feature.Members)
            {
                Include(member.Ref);
                if (member.Ref.Type == Kind.Way && doc.Find(member.Ref) is { } way)
                    foreach (var id in way.Nodes)
                        Parents(Key.N(id));
            }
        }
    }

    public static ValidationResults Scan(
        IReadOnlyList<Feature> features,
        CancellationToken token,
        params Func<Document, ValidationBatch>[] rules
    )
    {
        // Build worker-owned parent and spatial indexes. Never read the live editor on this thread.
        var doc = new Document();
        foreach (var chunk in features.Chunk(4096))
        {
            token.ThrowIfCancellationRequested();
            doc.Merge(chunk);
        }
        var results = new ValidationResults();
        var checks = rules.Select(begin => begin(doc)).ToArray();
        foreach (var feature in features)
        {
            token.ThrowIfCancellationRequested();
            results.Check(checks, feature);
        }
        results.Incomplete = checks.Any(batch => batch.Failed);
        return results;
    }
}
