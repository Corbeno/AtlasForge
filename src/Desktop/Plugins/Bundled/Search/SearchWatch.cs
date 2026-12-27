using System.Text.RegularExpressions;
using Avalonia.Controls;

namespace AtlasForge;

/// <summary>One local search per editor. Coalesce downloads before updating the inspector.</summary>
internal sealed class SearchWatch
{
    Button? stop;
    Session? active;
    bool addingMatches;
    internal bool Running => active != null;

    internal void Configure(PluginBuilder plugin)
    {
        plugin.Add("search.stop", UiSlot.StatusLeft, _ =>
        {
            stop = Ui.Btn("Stop searching", () => Set(null));
            stop.IsVisible = false;
            stop.MinHeight = 0;
            stop.Padding = new(9, 1);
            return stop;
        });
        plugin.On(EditorEvent.Tick, Update);
        plugin.On(EditorEvent.SelectionChanged, _ =>
        {
            if (Running && !addingMatches)
                Set(null);
        });
        plugin.On(EditorEvent.DocumentReplaced, _ => Set(null));
        plugin.On(EditorEvent.Closed, _ => Set(null));
    }

    internal void Set(Session? next)
    {
        active?.Dispose();
        active = next;
        if (stop != null)
        {
            stop.IsVisible = next != null;
            ToolTip.SetTip(stop, next?.Query);
        }
    }

    static bool Busy(Editor editor) =>
        editor.IsBusy
        || editor.PendingOperation != null
        || editor.HasPendingEdits
        || editor.OwnedWindows.Count > 0;

    async void Update(Editor editor)
    {
        if (active is not { } current || current.Working)
            return;

        try
        {
            if (current.Pending.Count > 0)
                await current.MatchPending();
            if (active != current || current.Results.Count == 0 || Busy(editor))
                return;

            // Keep the current inspector target last.
            var additions = current
                .Results.Where(f =>
                    ReferenceEquals(editor.Doc.Find(f.Key), f) && !editor.Selection.Contains(f.Key)
                )
                .Select(f => f.Key)
                .ToArray();
            current.Results.Clear();
            if (additions.Length == 0)
                return;

            // SelectMany raises SelectionChanged synchronously. Ignore only our own update.
            addingMatches = true;
            try
            {
                editor.SelectMany(additions.Concat(editor.Selection));
            }
            finally
            {
                addingMatches = false;
            }
        }
        catch (Exception ex)
        {
            if (active != current)
                return;
            Set(null);
            _ = editor.Alert(
                "Local search stopped",
                ex is RegexMatchTimeoutException ? "Regex timed out. Try a simpler pattern." : ex.Message
            );
        }
    }

    // Subscribe before taking the initial snapshot so downloads during the first scan cannot be lost.
    internal sealed class Session : IDisposable
    {
        readonly Document doc;
        readonly Func<Feature, bool> test;
        readonly CancellationTokenSource lifetime = new();
        internal string Query { get; }
        internal List<Feature> Pending { get; private set; } = [];
        internal List<Feature> Results { get; } = [];
        internal bool Working { get; private set; }
        internal bool Edited { get; private set; }

        internal Session(Document doc, string query, Func<Feature, bool> test)
        {
            this.doc = doc;
            this.test = test;
            Query = query;
            doc.Changed += Changed;
        }

        void Changed(DocumentChange change)
        {
            if (change.Kind != ChangeKind.Merge)
            {
                Edited = true;
                return;
            }
            foreach (var edit in change.Edits)
                if (edit.After is { Action: not "delete" } feature)
                    Pending.Add(feature);
        }

        internal async Task MatchPending()
        {
            var batch = Pending;
            Pending = [];
            Working = true;
            try
            {
                var token = lifetime.Token;
                var found = await Task.Run(
                    () =>
                        batch.FindAll(feature =>
                        {
                            token.ThrowIfCancellationRequested();
                            return test(feature);
                        }),
                    token
                );
                Results.AddRange(found);
            }
            finally
            {
                Working = false;
            }
        }

        public void Dispose()
        {
            doc.Changed -= Changed;
            lifetime.Cancel();
            lifetime.Dispose();
        }
    }
}
