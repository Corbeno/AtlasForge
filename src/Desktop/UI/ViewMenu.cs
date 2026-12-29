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
        if (groups.Children.Count != 0)
            groups.Children.Add(Rule());
        groups.Children.Add(Btn("Reset panel layout", () =>
            {
                viewMenu.Hide();
                ResetDocks();
            }));
        viewMenu.Content = new ScrollViewer
        {
            Content = groups,
            Width = 330,
            MaxHeight = 460,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
    }
}

/// <summary>Single-choice list with a search field for more than six options. Filtering keeps the selection.</summary>
public sealed class ViewChoices<T> : StackPanel
    where T : notnull
{
    readonly Dictionary<T, (Button Button, Control Check, string Search)> rows = new();

    /// <summary>ID of the current choice, even if it is hidden by the filter.</summary>
    public T Selected { get; private set; }

    /// <summary>Reports the new ID after the selection changes.</summary>
    public event Action<T>? Changed;

    /// <summary>Build a labeled group of choices for a menu or settings page.</summary>
    /// <param name="heading">Group title shown above the choices.</param>
    /// <param name="initial">ID of the initially selected row.</param>
    /// <param name="choices">Each row has a unique ID, title, description and bundled icon name.</param>
    public ViewChoices(
        string heading,
        T initial,
        params (T Id, string Title, string Detail, string Icon)[] choices
    )
    {
        Spacing = 5;
        Selected = initial;
        Children.Add(Section(heading));
        foreach (var choice in choices)
        {
            var tick = Icon("check", Mint);
            var button = Btn("", () => Select(choice.Id));
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var label = Col(
                2,
                Ui.T(choice.Title, bold: true),
                Ui.T(choice.Detail, UiMetrics.SmallFont, Muted)
            );
            label.Margin = new(12, 0);
            button.Content = Columns("Auto,*,22", Icon(choice.Icon), label, tick);
            AutomationProperties.SetName(button, $"{choice.Title}, {choice.Detail}");
            ToolTip.SetTip(button, choice.Detail);
            rows.Add(choice.Id, (button, tick, $"{choice.Title} {choice.Detail}"));
            Children.Add(button);
        }
        Highlight();
        if (choices.Length <= 6)
            return;
        var filter = Field($"Filter {heading.ToLowerInvariant()}");
        Children.Insert(1, filter);
        var empty = Note("No matching views");
        empty.IsVisible = false;
        Children.Add(empty);
        filter.TextChanging += (_, _) =>
        {
            var term = filter.Text?.Trim() ?? "";
            foreach (var row in rows.Values)
                row.Button.IsVisible = row.Search.Contains(term, StringComparison.OrdinalIgnoreCase);
            empty.IsVisible = !rows.Values.Any(row => row.Button.IsVisible);
        };
    }

    /// <summary>Mark the row with this ID as selected and raise Changed if it differs.</summary>
    /// <param name="id">ID supplied in the choices list. Filtering the list does not change the selected ID.</param>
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
        foreach (var (id, row) in rows)
        {
            bool selected = EqualityComparer<T>.Default.Equals(id, Selected);
            row.Check.IsVisible = selected;
            AutomationProperties.SetItemStatus(row.Button, selected ? "Selected" : "");
            row.Button.Background = selected ? ActiveTool : Brushes.Transparent;
        }
    }
}
