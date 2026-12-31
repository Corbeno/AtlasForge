using System.Diagnostics;

namespace AtlasForge;

static partial class Checks
{
    public static void Scale()
    {
        foreach (int count in new[] { 10_000, 100_000, 1_000_000 })
            MeasureLoad(count);
        ProfileBatch(new Document(), "nodes", Nodes(1_000_000));

        const int segments = 10_000;
        var document = new Document();
        var keys = Enumerable.Range(1, segments).Select(i => new Key(Kind.Way, i)).ToArray();
        document.Merge(Nodes(segments + 1));
        ProfileBatch(
            document,
            "ways",
            keys.Select(key => new Feature(key, 1, default, [key.Id, key.Id + 1]))
        );
        Measure("Selection summary for 10,000 ways", () =>
        {
            var selection = new MenuSelection(document, keys);
            if (!selection.Complete || selection.Ways != segments)
                throw new InvalidOperationException("Incomplete selection.");
        });
        var edit = new TopologyEdit(document, keys);
        Measure("Stage a join of 10,000 ways", () =>
        {
            edit.Combine();
            if (!edit.HasChanges || edit.Focus.Count != 1)
                throw new InvalidOperationException("Expected one joined way.");
        });
        var before = GC.GetTotalMemory(true);
        Measure("Commit and index the join", () => edit.Apply());
        Program.Log(
            $"Net live heap delta after join including undo {GC.GetTotalMemory(true) - before:N0} bytes"
        );
        Measure("Undo and reindex", () => document.History(false));
        Program.Log(
            $"Net live heap delta after undo including redo {GC.GetTotalMemory(true) - before:N0} bytes"
        );
        GC.KeepAlive(edit);
        ProfileBatch(
            document,
            "relations",
            keys.Select(key => new Feature(
                new Key(Kind.Relation, key.Id),
                1,
                default,
                [],
                members: [new Member(key, "")]
            ))
        );
        GC.KeepAlive(document);
    }

    static void ProfileBatch(Document document, string kind, IEnumerable<Feature> source)
    {
        var baseline = GC.GetTotalMemory(true);
        var batch = source.ToArray();
        var data = GC.GetTotalMemory(true);
        Measure($"Merge and index {batch.Length:N0} {kind}", () => document.Merge(batch));
        var indexed = GC.GetTotalMemory(true);
        Program.Log(
            $"Approximate retained bytes per {kind} entry: features and input array {(data - baseline) / (double)batch.Length:F1}, document and indexes {(indexed - data) / (double)batch.Length:F1}"
        );
        GC.KeepAlive(batch);
        GC.KeepAlive(document);
    }

    static IEnumerable<Feature> Nodes(int count)
    {
        for (int i = 0; i < count; i++)
            yield return new Feature(Key.N(i + 1), 1, new(8_000_000 + i % 1000, 8_000_000 + i / 1000), []);
    }

    static void MeasureLoad(int count)
    {
        var document = new Document();
        Measure($"Generate, merge and index {count:N0} nodes", () => document.Merge(Nodes(count)));
        if (document.Index.Shapes.Count != count)
            throw new InvalidOperationException("Incomplete index.");
    }

    static void Measure(string name, Action action)
    {
        var start = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        action();
        watch.Stop();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Program.Log(
            $"{name} took {watch.Elapsed.TotalMilliseconds:F2} ms and allocated {bytes:N0} bytes on this thread."
        );
    }
}
