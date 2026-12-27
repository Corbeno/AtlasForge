using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using static AtlasForge.Ui;
using K = Avalonia.Input.Key;

namespace AtlasForge;

internal enum SelectionMode
{
    Replace,
    Add,
    Remove,
    Keep,
}

internal sealed record LocalOptions(
    string Query = "",
    bool Sensitive = false,
    bool Regex = false,
    SelectionMode Mode = SelectionMode.Replace
);

internal sealed class LocalSearchHistory
{
    internal const string Key = "search.local.history";
    internal const int Limit = 20;
    public LocalOptions Last { get; set; } = new();
    public List<LocalOptions> Recent { get; set; } = [];

    internal static LocalSearchHistory Load(PluginPreferences preferences)
    {
        var saved = preferences.Get(Key, new LocalSearchHistory());
        if (saved.Last?.Query == null)
            saved.Last = new();
        saved.Recent = (saved.Recent ?? [])
            .Where(item => !string.IsNullOrWhiteSpace(item?.Query))
            .DistinctBy(item => item.Query)
            .Take(Limit)
            .ToList();
        return saved;
    }

    internal void Record(LocalOptions options)
    {
        Recent.RemoveAll(item => item.Query == options.Query);
        Recent.Insert(0, options);
        if (Recent.Count > Limit)
            Recent.RemoveAt(Limit);
    }
}

internal sealed class LocalSearchDialog : Window
{
    readonly Editor editor;
    readonly LocalSearchHistory history;
    readonly Button recent = Btn("", null, "chevron", "Search history (↓)", flat: true);
    readonly MenuFlyout menu = new() { Placement = PlacementMode.BottomEdgeAlignedLeft };
    readonly TextBox query;
    readonly CheckBox sensitive;
    readonly CheckBox regex;
    readonly CheckBox keep;
    readonly SearchWatch watch;
    readonly ComboBox mode = new()
    {
        ItemsSource = new[]
        {
            "Replace selection",
            "Add to selection",
            "Remove from selection",
            "Keep only matches",
        },
        SelectedIndex = 0,
        MinWidth = 210,
    };
    readonly TextBlock status = Note("");
    readonly Button submit;
    readonly CancellationTokenSource lifetime;
    LocalOptions Options =>
        new(
            query.Text ?? "",
            sensitive.IsChecked == true,
            regex.IsChecked == true,
            (SelectionMode)mode.SelectedIndex
        );

    internal LocalSearchDialog(Editor editor, CancellationToken token, SearchWatch watch)
    {
        this.editor = editor;
        this.watch = watch;
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        Title = "Search local data";
        Width = 570;
        MinWidth = 490;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = AtlasForge.Theme.Panel;
        history = LocalSearchHistory.Load(editor.Preferences);
        query = Field("building=yes");
        query.MaxLength = 2048;
        recent.Padding = new(6, 0);
        recent.MinHeight = 0;
        FlyoutBase.SetAttachedFlyout(query, menu);
        recent.Click += (_, _) => FlyoutBase.ShowAttachedFlyout(query);
        query.InnerRightContent = recent;
        sensitive = Toggle("Case sensitive", false, _ => { });
        regex = Toggle("Regular expressions", false, _ => { });
        keep = Toggle("Keep searching", watch.Running, _ => { });
        ToolTip.SetTip(
            keep,
            "With Replace or Add, highlight new matches until you change or clear the selection."
        );
        mode.SelectionChanged += (_, _) => keep.IsEnabled = CanKeepSearching;
        Restore(history.Last);
        keep.IsEnabled = CanKeepSearching;
        RefreshHistory();
        submit = Btn("Select", Submit, accent: true);
        status.Text = Counts();
        var layout = Col(
            12,
            T("Search tags in all loaded data"),
            query,
            Row(12, sensitive, regex, keep),
            Rule(),
            Columns("*,*", T("building=* -name=*"), Note("Buildings without a name")),
            Columns("*,*", T("type:way (closed OR new)"), Note("Closed ways or new ways")),
            Columns("*,*", T("name~\"^(Main|Park)\""), Note("Names starting with Main or Park")),
            Note(
                "Use spaces for AND, OR for alternatives and - to exclude. Quote values with spaces. Use ~ for a regex or enable regular expressions for both keys and values."
            ),
            Rule(),
            status,
            Columns("Auto,*,Auto", mode, new Border(), Row(8, Btn("Cancel", () => Close()), submit))
        );
        layout.Margin = new(20);
        Content = layout;
        Opened += (_, _) =>
        {
            query.Focus();
            query.SelectAll();
        };
        Closed += (_, _) =>
        {
            lifetime.Cancel();
            lifetime.Dispose();
            history.Last = Options;
            editor.SetPreference(LocalSearchHistory.Key, history);
        };
        AddHandler(
            KeyDownEvent,
            (_, e) =>
            {
                if (menu.IsOpen)
                    return;
                if (e.Key == K.Down && query.IsFocused && recent.IsEnabled)
                    FlyoutBase.ShowAttachedFlyout(query);
                else if (e.Key == K.Escape && !mode.IsDropDownOpen)
                    Close();
                else if (e.Key == K.Enter && query.IsFocused)
                    Submit();
                else
                    return;
                e.Handled = true;
            },
            RoutingStrategies.Tunnel
        );
    }

    bool CanKeepSearching => (SelectionMode)mode.SelectedIndex is SelectionMode.Replace or SelectionMode.Add;

    void Restore(LocalOptions options)
    {
        query.Text = options.Query;
        sensitive.IsChecked = options.Sensitive;
        regex.IsChecked = options.Regex;
        mode.SelectedIndex = Enum.IsDefined(options.Mode) ? (int)options.Mode : 0;
    }

    void RefreshHistory()
    {
        menu.Items.Clear();
        recent.IsEnabled = history.Recent.Count > 0;
        foreach (var entry in history.Recent)
        {
            var label = T(entry.Query);
            label.MaxWidth = MinWidth - 90;
            var item = new MenuItem { Header = label };
            ToolTip.SetTip(item, entry.Query);
            item.Click += (_, _) =>
            {
                Restore(entry);
                status.Text = Counts();
                query.Focus();
                query.SelectAll();
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var clear = new MenuItem { Header = "Clear search history" };
        clear.Click += (_, _) =>
        {
            history.Recent.Clear();
            recent.IsEnabled = false;
            query.Clear();
            query.Focus();
            status.Text = Counts();
        };
        menu.Items.Add(clear);
    }

    string Counts() => $"{editor.Doc.Items.Count:N0} loaded objects  ·  {editor.Selection.Count:N0} selected";

    internal static Key[] Combine(
        SelectionMode mode,
        IReadOnlyList<Key> selection,
        IReadOnlyList<Key> matches
    ) =>
        mode switch
        {
            SelectionMode.Add => selection.Union(matches).ToArray(),
            SelectionMode.Remove => selection.Except(matches).ToArray(),
            SelectionMode.Keep => selection.Intersect(matches).ToArray(),
            _ => matches.ToArray(),
        };

    async void Submit()
    {
        if (!submit.IsEnabled)
            return;
        var options = Options with { Query = query.Text?.Trim() ?? "" };
        if (options.Query.Length == 0)
        {
            status.Text = "Enter a search expression, or * for all objects.";
            query.Focus();
            return;
        }
        var token = lifetime.Token;
        SearchWatch.Session? candidate = null;
        try
        {
            if (editor.IsBusy || editor.PendingOperation != null || !editor.ApplyPendingEdits())
            {
                status.Text = "Finish or cancel the current edit before searching.";
                return;
            }
            var selection = editor.Selection;
            var test = new LocalQuery(
                options.Query,
                options.Sensitive,
                options.Regex,
                selection.ToHashSet()
            ).Compile();
            if (CanKeepSearching && keep.IsChecked == true)
                candidate = new(editor.Doc, options.Query, test);
            keep.IsEnabled = false;
            submit.IsEnabled =
                query.IsEnabled =
                mode.IsEnabled =
                sensitive.IsEnabled =
                regex.IsEnabled =
                    false;
            status.Text = "Searching loaded data…";
            List<Key> matches = [];
            List<Key> Search(IReadOnlyList<Feature> features, CancellationToken cancel)
            {
                List<Key> found = [];
                foreach (var feature in features)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (test(feature))
                        found.Add(feature.Key);
                }
                return found;
            }
            bool current;
            if (candidate != null)
            {
                var snapshot = editor.Doc.Items.Values.ToArray();
                matches = await Task.Run(() => Search(snapshot, token), token);
                current = !candidate.Edited;
            }
            else
                current = await editor.AnalyzeRegionAsync<List<Key>>(
                    "Local search",
                    (features, cancel) => [new(1, Search(features, cancel))],
                    found => matches = found,
                    token: token
                );
            token.ThrowIfCancellationRequested();
            if (!current || !selection.SequenceEqual(editor.Selection))
                status.Text = "The map changed. Search again to use the latest data.";
            else
            {
                history.Record(options);
                if (candidate == null && matches.Count == 0 && options.Mode != SelectionMode.Keep)
                {
                    watch.Set(null);
                    RefreshHistory();
                    status.Text = "No matching objects. Selection unchanged.";
                    return;
                }
                editor.Hover = null;
                editor.SelectMany(Combine(options.Mode, selection, matches));
                watch.Set(candidate);
                candidate = null;
                Close();
            }
        }
        catch (OperationCanceledException)
        {
            status.Text = "Search cancelled.";
        }
        catch (RegexMatchTimeoutException)
        {
            status.Text = "Regex timed out. Try a simpler pattern.";
        }
        catch (Exception ex)
        {
            status.Text = ex.Message;
        }
        finally
        {
            candidate?.Dispose();
            if (IsVisible)
            {
                keep.IsEnabled = CanKeepSearching;
                submit.IsEnabled =
                    query.IsEnabled =
                    mode.IsEnabled =
                    sensitive.IsEnabled =
                    regex.IsEnabled =
                        true;
                query.Focus();
            }
        }
    }
}
