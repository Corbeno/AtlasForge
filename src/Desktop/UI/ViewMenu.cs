using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using static AtlasForge.Theme;
using static AtlasForge.Ui;

namespace AtlasForge;

partial class Editor
{
    /// <summary>Choose the editable data provider for this window by plugin ID. Resets the previous provider. Local mode stays unchanged.</summary>
    public bool SelectDataSource(string id) =>
        SwitchSource<IDataSource>(id, nameof(IDataSource.Reset), s => s.Reset());

    /// <summary>Choose the overview tile provider for this window by plugin ID.</summary>
    public bool SelectTileSource(string id) =>
        SwitchSource<ITileSource>(id, nameof(ITileSource.Deactivate), s => s.Deactivate());

    bool SwitchSource<T>(string id, string operation, Action<T> stop)
        where T : class
    {
        if (GetService<T>(id) == null)
            return false;
        if (plugins.SourceId<T>() == id)
            return true;
        plugins.WithSource(operation, stop);
        plugins.SelectSource<T>(id);
        plugins.Notify(EditorEvent.SourceChanged, this);
        View(false);
        return true;
    }

    /// <summary>Opens the View menu when plugins provide display options.</summary>
    readonly Button viewButton = Btn("View", null, "layers", "Map display options", flat: true);

    /// <summary>Holds display options and pauses editor shortcuts while open.</summary>
    internal readonly Flyout viewMenu = new() { Placement = PlacementMode.BottomEdgeAlignedRight };

    /// <summary>Places plugin controls in a scrollable menu with dividers between groups.</summary>
    void ConfigureViewMenu()
    {
        ((StackPanel)viewButton.Content!).Children.Add(Icon("chevron", Muted, 14));
        viewButton.Flyout = viewMenu;
        var groups = Col(10);
        void Choices<T>(string name, Func<string, bool> select)
            where T : class
        {
            var ids = GetServices<T>().Keys.ToArray();
            if (ids.Length < 2)
                return;
            var choice = new ComboBox { ItemsSource = ids, SelectedItem = plugins.SourceId<T>() };
            choice.SelectionChanged += (_, _) =>
            {
                if (choice.SelectedItem is string id)
                    select(id);
            };
            viewMenu.Opening += (_, _) => choice.SelectedItem = plugins.SourceId<T>();
            groups.Children.Add(Columns("*,Auto", Ui.T(name), choice));
        }
        Choices<IDataSource>("Map data", SelectDataSource);
        Choices<ITileSource>("Overview", SelectTileSource);
        foreach (var layer in Layers)
            groups.Children.Add(LayerControls(layer));
        foreach (var (_, control) in plugins.Build(UiSlot.ViewMenu, this))
        {
            if (groups.Children.Count != 0)
                groups.Children.Add(Rule());
            groups.Children.Add(control);
        }
        viewMenu.Content = new ScrollViewer
        {
            Content = groups,
            Width = 304,
            MaxHeight = 460,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
    }
}

/// <summary>Single-choice list with a search field for more than six options. Filtering keeps the selection.</summary>
public sealed class ViewChoices<T> : StackPanel
    where T : notnull
{
    sealed record Choice(T Id, string Search, Grid Row, TextBlock Label, Control Check)
    {
        public bool Favorite { get; set; }
    }

    readonly List<Choice> rows = [];
    readonly StackPanel list = new();

    /// <summary>ID of the current choice, even if it is hidden by the filter.</summary>
    public T Selected { get; private set; }

    /// <summary>Reports the new ID after the selection changes.</summary>
    public event Action<T>? Changed;

    /// <summary>Reports the ID and new star state so the plugin can save it independently of selection.</summary>
    public event Action<T, bool>? FavoriteChanged;

    /// <summary>Build a compact list with starred choices first, preserving order within each group.</summary>
    /// <param name="heading">Group title shown above the choices.</param>
    /// <param name="initial">ID of the initially selected row.</param>
    /// <param name="choices">Unique ID, title, extra search text and initial star state. Use null for choices without a star.</param>
    public ViewChoices(
        string heading,
        T initial,
        params (T Id, string Title, string Keywords, bool? Favorite)[] choices
    )
    {
        Spacing = 6;
        Selected = initial;
        Children.Add(Section(heading));
        foreach (var (id, title, keywords, favorite) in choices)
        {
            var tick = Icon("check", Mint);
            var label = Ui.T(title);
            var button = Btn("", () => Select(id), flat: true);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Content = Columns("*,Auto", label, tick);
            button.Padding = new(9, 5);
            AutomationProperties.SetName(button, title);
            ToolTip.SetTip(button, title);
            var row = Columns("*,Auto", button);
            var choice = new Choice(id, $"{title} {keywords}", row, label, tick)
            {
                Favorite = favorite == true,
            };
            rows.Add(choice);
            if (favorite.HasValue)
            {
                var star = FavoriteButton(title, choice.Favorite, Brushes.Gold, saved =>
                {
                    choice.Favorite = saved;
                    var index = rows.OrderByDescending(r => r.Favorite).TakeWhile(r => r != choice).Count();
                    list.Children.Move(list.Children.IndexOf(row), index);
                    if (saved || row.IsKeyboardFocusWithin)
                        row.BringIntoView();
                    FavoriteChanged?.Invoke(id, saved);
                });
                Grid.SetColumn(star, 1);
                row.Children.Add(star);
            }
        }
        foreach (var choice in rows.OrderByDescending(r => r.Favorite))
            list.Children.Add(choice.Row);
        if (choices.Length > 6)
        {
            var filter = Field($"Filter {heading.ToLowerInvariant()}");
            Children.Add(filter);
            Children.Add(
                new ScrollViewer
                {
                    Content = list,
                    MaxHeight = 6 * UiMetrics.ControlHeight,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                }
            );
            var empty = Note("No matches");
            empty.IsVisible = false;
            Children.Add(empty);
            filter.TextChanging += (_, _) =>
            {
                var term = filter.Text?.Trim() ?? "";
                foreach (var row in rows)
                    row.Row.IsVisible = row.Search.Contains(term, StringComparison.OrdinalIgnoreCase);
                empty.IsVisible = !rows.Any(r => r.Row.IsVisible);
            };
            DetachedFromVisualTree += (_, _) => filter.Text = "";
        }
        else
            Children.Add(list);
        Highlight();
    }

    /// <summary>Mark the row with this ID as selected and raise Changed if it differs.</summary>
    /// <param name="id">ID supplied in the choice list. Filtering the list does not change the selected ID.</param>
    public void Select(T id)
    {
        if (EqualityComparer<T>.Default.Equals(id, Selected))
            return;
        Selected = id;
        Highlight();
        Changed?.Invoke(id);
    }

    void Highlight()
    {
        foreach (var row in rows)
        {
            bool selected = EqualityComparer<T>.Default.Equals(row.Id, Selected);
            row.Check.IsVisible = selected;
            row.Label.Foreground = selected ? Mint : AtlasForge.Theme.Text;
            row.Label.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
            AutomationProperties.SetItemStatus(row.Row.Children[0], selected ? "Selected" : "");
            row.Row.Background = selected ? ActiveTool : Brushes.Transparent;
        }
    }
}
