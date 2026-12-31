using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace AtlasForge;

partial class SmokeEditor
{
    // Run --recovery-write and --recovery-read in the same empty scratch directory.
    async Task ExerciseCrash(string folder, bool write)
    {
        try
        {
            var watch = Stopwatch.StartNew();
            if (write)
            {
                Camera.Center = Mercator.Project(48, 2);
                Camera.Zoom = 18;
                var doc = new Document();
                var count = Program.Args.Contains("--large") ? 250000 : 1000;
                var buildings = Program.Args.Contains("--buildings");
                doc.Merge(
                    buildings
                        ? Synthetic(110).Skip(5)
                        : Enumerable
                            .Range(3, count - 2)
                            .Select(i => new Feature(
                                Key.N(i),
                                1,
                                new(100000 + i % 1000 * 15, 200000 + i / 1000 * 15),
                                []
                            ))
                );
                doc.Merge([new Feature(Key.N(1), 1, new(1, 1), []), new Feature(Key.N(2), 1, new(2, 2), [])]);
                count = doc.Items.Count;
                Replace(doc, "Interrupted", false);
                IsLocal = false; // Connected, with downloads paused.
                var first = Doc.Node(Camera.Center);
                watch.Restart();
                Commit([first], first.Key);
                var during = Program.Args.Contains("--during-write");
                if (during)
                    await Task.Delay(10);
                else
                    await WaitForSnapshot(folder);
                var second = Doc.Node(Camera.Center + new Avalonia.Point(5, 6));
                var way = Doc.Way([first.Key.Id, second.Key.Id], false);
                Commit([second, way], way.Key);
                Commit(
                    [way with { Tags = new Dictionary<string, string> { ["highway"] = "path" } }],
                    way.Key
                );
                Commit([Doc.Items[Key.N(2)] with { Position = Camera.Center }], way.Key, Doc.Items[Key.N(1)]);
                Run("Undo");
                Run("Redo");
                if (during)
                    await WaitForSnapshot(folder);
                await Task.Delay(500);
                async Task WaitForSnapshot(string directory)
                {
                    for (var i = 0; i < 600 && !Directory.EnumerateFiles(directory, "*.afsession").Any(); i++)
                        await Task.Delay(50);
                    var snapshot = Directory.GetFiles(directory, "*.afsession").Single();
                    Program.Log(
                        $"Initial {count} objects in {watch.ElapsedMilliseconds} ms, {new FileInfo(snapshot).Length} bytes"
                    );
                }
                Program.Log(
                    $"Killing editor with {Doc.UnsavedChanges.Count} unsaved objects, {Doc.UndoCount} undo steps, revision {Doc.Revision}"
                );
                Process.GetCurrentProcess().Kill();
                return;
            }
            var dialog = OwnedWindows.Single(w => w.Title == "Recover session");
            var restore = dialog
                .GetVisualDescendants()
                .OfType<Button>()
                .Single(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Restore"));
            restore.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            for (var i = 0; i < 1200 && IsBusy; i++)
                await Task.Delay(50);
            Program.Log(
                $"Recovered {Doc.UnsavedChanges.Count} unsaved objects, {Doc.UndoCount} undo steps, revision {Doc.Revision} in {watch.ElapsedMilliseconds} ms, peak {Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MiB"
            );
            if (
                Doc.UnsavedChanges.Count != 5
                || Doc.UndoCount != 4
                || Doc.Revision != 8
                || IsLocal
                || Downloads.Live
                || Doc.Changes != 5
                || Doc.Find(Key.N(-1))?.Position != Mercator.Project(48, 2)
                || Doc.Find(Key.N(-2))?.Position != Mercator.Project(48, 2) + new Avalonia.Point(5, 6)
                || Doc.Find(new(Kind.Way, -3))?.Nodes.SequenceEqual([-1L, -2L]) != true
                || Doc.Find(new(Kind.Way, -3))?.Get("highway") != "path"
                || !Doc.Removed.ContainsKey(Key.N(1))
                || Doc.Find(Key.N(2))?.Position != Mercator.Project(48, 2)
            )
                throw new InvalidOperationException("Lost edits during recovery.");
            Run("Undo");
            if (Doc.Find(Key.N(1)) == null || Doc.Find(Key.N(2))?.Position != new Avalonia.Point(2, 2))
                throw new InvalidOperationException("Undo lost the original geometry.");
            Run("Redo");
            Program.Log("Crash recovery passed.");
        }
        catch (Exception error)
        {
            Program.Log(error.ToString());
            throw;
        }
        closing = true;
        Close();
    }
}
