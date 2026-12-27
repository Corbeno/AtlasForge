using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using static AtlasForge.Theme;
using static AtlasForge.Ui;

namespace AtlasForge;

internal sealed class FeatureHistory
{
    static readonly IBrush Added = Brush.Parse("#72E69F");
    static readonly IBrush Removed = Brush.Parse("#FF8585");
    static readonly IBrush Modified = Brush.Parse("#FFDA68");

    static string Date(OsmRevision? revision) =>
        revision?.Timestamp?.LocalDateTime.ToString("d MMM yyyy") ?? "Date unknown";

    Button? button;
    HttpClient? client;
    internal Func<Key, CancellationToken, Task<Entry[]>> Lookup { get; set; }

    internal FeatureHistory() => Lookup = (key, token) => Fetch(client ??= Network.Create(), key, token);

    internal void Register(PluginBuilder p)
    {
        p.Add(
            "live.history",
            UiSlot.InspectorActions,
            e =>
            {
                button = Btn("", () => _ = Open(e), flat: true);
                button.Padding = new(0, 4);
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                Update(e);
                return button;
            },
            1000
        );
        p.On(EditorEvent.SelectionChanged, Update);
        p.On(EditorEvent.Closed, _ => client?.Dispose());
    }

    static Feature? Selected(Editor e) =>
        e.Selection.Count == 1 && e.Selected is { Type: Kind.Node or Kind.Way } key ? e.Doc.Find(key) : null;

    void Update(Editor e)
    {
        if (button == null)
            return;
        var feature = Selected(e);
        button.IsVisible = feature != null;
        if (feature == null)
            return;
        button.IsEnabled = feature.Key.Id > 0;
        var revision = feature.Revision;
        var user = revision?.User ?? "Unknown editor";
        var date = Date(revision);
        var summary = $"Last edited by: {user} - {date}";
        button.Content = button.IsEnabled ? T(summary, 12, Mint) : T("Unpublished", 12, Muted);
        ToolTip.SetTip(
            button,
            button.IsEnabled
                ? $"{summary}\nView history for {feature.Key}"
                : "New features have no OpenStreetMap history yet."
        );
    }

    async Task Open(Editor editor)
    {
        if (Selected(editor) is not { Key.Id: > 0 } feature)
            return;
        using var lifetime = new CancellationTokenSource();
        var dialog = new Window
        {
            Title = $"OpenStreetMap history — {feature.Key}",
            Width = 610,
            Height = 560,
            MinWidth = 400,
            MinHeight = 280,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Theme.Panel,
        };
        var status = Note("Loading history from OpenStreetMap…");
        var list = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            // Avalonia clears the entry while recycling an offscreen row.
            ItemTemplate = new FuncDataTemplate<Entry>(
                (item, _) => item == null ? new Border() : RowFor(item)
            ),
        };
        var close = Btn("Close", dialog.Close);
        close.IsCancel = true;
        var layout = new Grid { RowDefinitions = new("Auto,*,Auto"), Margin = new(18) };
        layout.Children.Add(Col(6, T($"{feature.Key}  ·  Edit history", 19, bold: true), status, Rule()));
        var scroll = new ScrollViewer { Content = list };
        Grid.SetRow(scroll, 1);
        layout.Children.Add(scroll);
        var footer = Columns("*,Auto", Note("© OpenStreetMap contributors"), close);
        footer.Margin = new(0, 10, 0, 0);
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);
        dialog.Content = layout;
        dialog.Closed += (_, _) => lifetime.Cancel();
        var closed = dialog.ShowDialog(editor);
        try
        {
            var entries = await Lookup(feature.Key, lifetime.Token);
            if (!lifetime.IsCancellationRequested)
            {
                list.ItemsSource = entries;
                status.Text =
                    entries.Length == 0
                        ? "No public versions available."
                        : $"{entries.Length} public version{(entries.Length == 1 ? "" : "s")}  ·  Newest first";
            }
        }
        catch (Exception ex)
        {
            if (!lifetime.IsCancellationRequested)
                status.Text =
                    ex is OperationCanceledException
                        ? "History request timed out. Reopen to retry."
                        : $"Could not load history. {ex.Message}";
        }
        await closed;
    }

    internal sealed record Entry(Feature Version, Feature? Previous);

    internal static async Task<Entry[]> Fetch(HttpClient client, Key key, CancellationToken token)
    {
        var kind = key.Type.ToString().ToLowerInvariant();
        var uri = $"https://api.openstreetmap.org/api/0.6/{kind}/{key.Id}/history.json";
        var bytes = await client.GetByteArrayAsync(uri, token).ConfigureAwait(false);
        using var stream = new MemoryStream(bytes);
        var versions = Osm.ReadJson(stream)
            .Where(f => f.Key == key)
            .OrderByDescending(f => f.Version)
            .ToArray();
        return versions.Select((f, i) => new Entry(f, versions.ElementAtOrDefault(i + 1))).ToArray();
    }

    static Control RowFor(Entry entry)
    {
        var f = entry.Version;
        var rev = f.Revision;
        var changeset = rev?.Changeset is long id ? $"Changeset #{id}" : "Changeset unknown";
        var badge = new Border
        {
            Background = Raised,
            CornerRadius = new(5),
            Padding = new(8, 4),
            Margin = new(0, 10, 12, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Child = T($"v{f.Version}", 13, Text, true),
        };
        var heading = Columns(
            "*,Auto",
            T(rev?.User ?? "Unknown editor", 15, bold: true),
            T(Date(rev), 13, Muted)
        );
        var body = Col(3, heading, T(changeset, 12, Muted));
        body.Margin = new(0, 10, 0, 10);
        var details = Col(5);
        foreach (var line in Details(entry))
            details.Children.Add(Note(line));
        foreach (var tag in Tags(entry))
            details.Children.Add(TagRow(tag));
        if (details.Children.Count > 0)
        {
            details.Margin = new(0, 6, 0, 0);
            body.Children.Add(details);
        }
        var row = Col(0, Columns("Auto,*", badge, body), Rule());
        row.Margin = new(0, 0, 16, 0);
        return row;
    }

    internal sealed record TagChange(string Key, string? Before, string? After);

    static Control TagRow(TagChange tag)
    {
        var (symbol, ink) =
            tag.Before == null ? ("+", Added)
            : tag.After == null ? ("−", Removed)
            : ("~", Modified);
        static string Value(string? value) => string.IsNullOrEmpty(value) ? "“”" : value;
        var value =
            tag.Before == null || tag.After == null
                ? Value(tag.After ?? tag.Before)
                : $"{Value(tag.Before)} → {Value(tag.After)}";
        var key = T(tag.Key, 13, ink, true);
        key.TextWrapping = TextWrapping.Wrap;
        key.Margin = new(0, 0, 10, 0);
        var text = T(value, 13, ink);
        text.TextWrapping = TextWrapping.Wrap;
        var mark = T(symbol, 15, ink, true);
        mark.VerticalAlignment = key.VerticalAlignment = VerticalAlignment.Top;
        return Columns("20,2*,5*", mark, key, text);
    }

    internal static IEnumerable<string> Details(Entry entry)
    {
        var f = entry.Version;
        var old = entry.Previous;
        if (f.Revision?.Visible == false)
        {
            yield return "Deleted";
            yield break;
        }
        if (old == null || old.Version != f.Version - 1)
        {
            yield return f.Version == 1 ? "Created" : "Previous version unavailable";
            if (f.Version > 1)
                foreach (var (key, value) in f.Tags.OrderBy(t => t.Key, StringComparer.Ordinal))
                    yield return $"{key} = {value}";
            old = null;
        }
        else if (old.Revision?.Visible == false)
        {
            yield return "Restored";
            old = null;
        }

        if (f.Key.Type == Kind.Node && old?.Position != f.Position)
            yield return FormattableString.Invariant(
                $"Location  {Mercator.Lat(f.Position.Y):F7}, {Mercator.Lon(f.Position.X):F7}"
            );
        if (f.Key.Type == Kind.Way && (old == null || !old.Nodes.SequenceEqual(f.Nodes)))
            yield return old == null ? $"{f.Nodes.Length} node references"
            : old.Nodes.Length == f.Nodes.Length ? "Node references or order changed"
            : $"Node references  {old.Nodes.Length} → {f.Nodes.Length}";
    }

    internal static IEnumerable<TagChange> Tags(Entry entry)
    {
        var (f, old) = entry;
        if (f.Revision?.Visible == false || (f.Version > 1 && old?.Version != f.Version - 1))
            yield break;
        var before = old?.Revision?.Visible == false ? Feature.Empty : old?.Tags ?? Feature.Empty;
        foreach (var key in before.Keys.Union(f.Tags.Keys).Order(StringComparer.Ordinal))
        {
            var from = before.GetValueOrDefault(key);
            var to = f.Tags.GetValueOrDefault(key);
            if (from != to)
                yield return new(key, from, to);
        }
    }
}
