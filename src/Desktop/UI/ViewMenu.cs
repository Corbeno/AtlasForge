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
    readonly Button viewButton = Btn("View", null, "layers", "Map views and imagery", flat: true);
    readonly Flyout viewMenu = new() { Placement = PlacementMode.BottomEdgeAlignedRight };

    void ConfigureViewMenu()
    {
        ((StackPanel)viewButton.Content!).Children.Add(Icon("chevron", Muted, 14));
        viewButton.Flyout = viewMenu;
        var groups = Col(10, DisplayControls(), Rule(), ImageryControls());
        viewMenu.Content = new ScrollViewer
        {
            Content = groups,
            Width = 330,
            MaxHeight = 460,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
    }

    Control DisplayControls()
    {
        var labels = PreferenceToggle("Labels", overlay.Names, v =>
        {
            overlay.Names = v;
            overlay.InvalidateVisual();
        });
        var nodes = PreferenceToggle("Nodes", Map.Nodes, v =>
        {
            Map.Nodes = v;
            Map.RequestNextFrameRendering();
        });
        ToolTip.SetTip(
            nodes,
            $"Untagged vertices appear from zoom {RenderMetrics.VertexZoom}.\nWhite vertices belong to one way, gray vertices are shared, and rings mark tagged nodes."
        );
        return Col(5, Section("Map display"), Row(24, labels, nodes));
    }
}

// Each group owns its selection, independently of the visible (filtered) rows.
internal sealed class ViewChoices<T> : StackPanel
    where T : notnull
{
    readonly Dictionary<T, (Button Button, Control Check, string Search)> rows = new();
    public T Selected { get; private set; }
    public event Action<T>? Changed;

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
