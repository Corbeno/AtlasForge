using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AtlasForge;

/// <summary>A worker's progress report with an optional preview result.</summary>
/// <param name="Fraction">Completion from zero to one.</param>
/// <param name="Result">Value to show when Publish is true.</param>
/// <param name="Publish">False to update progress only.</param>
public readonly record struct AnalysisUpdate<T>(double Fraction, T Result, bool Publish = true);

partial class Editor
{
    readonly StackPanel jobs = Ui.Row(6);

    /// <summary>Stream a scoped analysis on a worker. The status bar lets the user cancel. Start on the UI thread.</summary>
    /// <param name="title">Name shown while running.</param>
    /// <param name="analyze">Yield updates from the immutable feature snapshot. Observe cancellation and avoid UI access.</param>
    /// <param name="publish">Show each preview on the UI thread. Clear previews on cancellation or stale results.</param>
    /// <param name="keys">Optional keys to include, for example Selection. Mutually exclusive with bounds.</param>
    /// <param name="bounds">Optional world rectangle. Includes indexed shapes entirely inside it.</param>
    /// <param name="token">Caller cancellation linked with document lifetime and the cancel button.</param>
    /// <returns>False when relevant edits invalidated the result. Cancellation throws OperationCanceledException.</returns>
    public async Task<bool> AnalyzeRegionAsync<T>(
        string title,
        Func<IReadOnlyList<Feature>, CancellationToken, IEnumerable<AnalysisUpdate<T>>> analyze,
        Action<T> publish,
        IEnumerable<Key>? keys = null,
        Rect? bounds = null,
        CancellationToken token = default
    )
    {
        Dispatcher.UIThread.VerifyAccess();
        if (keys != null && bounds != null)
            throw new ArgumentException("Choose either keys or bounds.");
        using var source = CancellationTokenSource.CreateLinkedTokenSource(DocumentLifetime, token);
        var cancel = source.Token;
        cancel.ThrowIfCancellationRequested();
        var document = Doc;
        var filter = keys?.ToHashSet();
        IEnumerable<Feature> records =
            filter != null ? filter.Select(document.Find).OfType<Feature>()
            : bounds is { } region ? document.Index.Enclosed(region)
            : document.Items.Values;
        var snapshot = Array.AsReadOnly(records.ToArray());
        bool stale = false;
        void Changed(DocumentChange change)
        {
            if (filter != null)
                stale |= change.AffectedKeys.Any(filter.Contains);
            else if (bounds is { } area)
                stale |= change.Bounds is { } box && area.Inflate(0.000001).Intersects(box.Inflate(0.000001));
            else
                stale = true;
        }
        var label = Ui.T(title);
        var row = Ui.Row(4, label, Ui.Btn("Cancel", () => source.Cancel()));
        jobs.Children.Add(row);
        document.Changed += Changed;
        try
        {
            await Task.Run(
                () =>
                {
                    foreach (var update in analyze(snapshot, cancel))
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (
                            !Dispatcher.UIThread.Invoke(() =>
                            {
                                cancel.ThrowIfCancellationRequested();
                                if (stale || Doc != document)
                                    return false;
                                label.Text = $"{title} {Math.Clamp(update.Fraction, 0, 1):P0}";
                                if (update.Publish)
                                    publish(update.Result);
                                return !stale;
                            })
                        )
                            break;
                    }
                },
                cancel
            );
            cancel.ThrowIfCancellationRequested();
            return !stale && Doc == document;
        }
        finally
        {
            document.Changed -= Changed;
            jobs.Children.Remove(row);
        }
    }
}
