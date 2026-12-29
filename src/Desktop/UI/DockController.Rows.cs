using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

internal sealed partial class DockController
{
    sealed class DockTab(string id, string title, DockDefaults defaults) : TabItem
    {
        protected override Type StyleKeyOverride => typeof(TabItem);
        public string Id => id;
        public string Title => title;
        public DockDefaults Defaults => defaults;
        public Button? CloseButton { get; set; }
    }

    sealed class DockStrip : TabControl
    {
        protected override Type StyleKeyOverride => typeof(TabControl);
        public IEnumerable<DockTab> Tabs => Items.Cast<DockTab>();
        public IEnumerable<string> PanelIds => Tabs.Select(tab => tab.Id);

        public void ShowTab(DockTab tab, TabGroup group, bool select)
        {
            if (!Items.Contains(tab))
            {
                // Avalonia retains IsSelected on a removed tab. A contextual panel
                // reappearing in the background must not displace the current selection.
                if (!select && SelectedIndex >= 0 && tab.IsSelected)
                    tab.IsSelected = false;
                var rank = group.Rank(tab.Id);
                var index = Tabs.TakeWhile(sibling => group.Rank(sibling.Id) <= rank).Count();
                Items.Insert(index, tab);
            }
            if (select || SelectedIndex < 0)
                SelectedItem = tab;
        }

        public Border CloseHost { get; } =
            new()
            {
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
    }

    readonly Dictionary<DockRow, DockStrip> strips = [];

    static WrapPanel CreateHeaderLayout(Thickness margin = default) => new() { Margin = margin };

    DockStrip CreateStrip(double left = 0)
    {
        var strip = new DockStrip
        {
            Background = Palette.Panel,
            ItemsPanel = new FuncTemplate<Panel?>(() => CreateHeaderLayout(new(left, 0, 36, 0))),
            Padding = new(0),
            ClipToBounds = true,
        };
        strip.SelectionChanged += (_, e) =>
        {
            if (e.Source == strip)
                strip.CloseHost.Child = (strip.SelectedItem as DockTab)?.CloseButton;
        };
        return strip;
    }

    DockStrip StripFor(string id, DockSide side)
    {
        var row = layout.RowFor(id, side);
        if (!strips.TryGetValue(row, out var strip))
        {
            strips[row] = strip = CreateStrip();
            strip.IsVisible = false;
            docks[side].Children.Add(strip);
            docks[side].Children.Add(strip.CloseHost);
        }
        return strip;
    }

    IEnumerable<DockRow> VisibleRows(DockSide side) =>
        layout.Stack(side).Where(row => strips.TryGetValue(row, out var strip) && strip.ItemCount != 0);

    void PlaceRow(string id, DockSide previous, DockSide side, DockTarget? target)
    {
        var old = layout.RowFor(id, previous);
        var destination = target?.Row ?? layout.Stack(side).First(row => row.Home);
        if (target is { Row: not null, Drop: DockDrop.Above or DockDrop.Below })
        {
            var rows = layout.Stack(side);
            var index = rows.IndexOf(destination) + (target.Drop == DockDrop.Below ? 1 : 0);
            destination.Weight /= 2;
            destination = new DockRow { Weight = destination.Weight };
            rows.Insert(index, destination);
        }
        if (old != destination)
            old.Panels.Remove(id);
        if (old != destination && !old.Home && old.Panels.Count == 0)
        {
            layout.Stack(previous).Remove(old);
            if (strips.Remove(old, out var empty))
            {
                docks[previous].Children.Remove(empty.CloseHost);
                docks[previous].Children.Remove(empty);
            }
        }
        if (target?.Insertion is { } slot)
        {
            destination.InsertTab(id, strips[destination].PanelIds, slot.Anchor, slot.Before);
        }
        else if (!destination.Home && old != destination)
            destination.Panels.Add(id);
    }

    bool ArrangeRows(DockSide side)
    {
        var grid = docks[side];
        var rows = VisibleRows(side).ToArray();
        foreach (var strip in grid.Children.OfType<DockStrip>())
            strip.CloseHost.IsVisible = strip.IsVisible = strip.ItemCount > 0;
        foreach (var divider in grid.Children.OfType<GridSplitter>().ToArray())
            grid.Children.Remove(divider);
        grid.RowDefinitions.Clear();
        grid.IsVisible = rows.Length > 0;
        foreach (var row in rows)
        {
            if (grid.RowDefinitions.Count > 0)
            {
                var divider = new GridSplitter
                {
                    ResizeDirection = GridResizeDirection.Rows,
                    ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    Background = Palette.Edge,
                };
                divider.PointerEntered += (_, _) => divider.Background = Palette.Mint;
                divider.PointerExited += (_, _) => divider.Background = Palette.Edge;
                ToolTip.SetTip(divider, "Drag to resize panels");
                divider.DragCompleted += (_, _) => SaveRows();
                divider.AddHandler(
                    Avalonia.Input.InputElement.KeyDownEvent,
                    (_, e) =>
                    {
                        if (e.Key is Avalonia.Input.Key.Up or Avalonia.Input.Key.Down)
                            SaveRows();
                    },
                    handledEventsToo: true
                );
                Grid.SetRow(divider, grid.RowDefinitions.Count);
                grid.RowDefinitions.Add(new RowDefinition(6, GridUnitType.Pixel));
                grid.Children.Add(divider);
            }
            Grid.SetRow(strips[row], grid.RowDefinitions.Count);
            Grid.SetRow(strips[row].CloseHost, grid.RowDefinitions.Count);
            grid.RowDefinitions.Add(new RowDefinition(row.Weight, GridUnitType.Star));
        }
        LimitRows(grid);
        return grid.IsVisible;

        void SaveRows()
        {
            // Avalonia converts star lengths to pixel-sized weights while splitting.
            // Preserve the share reserved for rows which are currently hidden.
            var total = rows.Sum(row => row.Weight);
            var sum = rows.Sum(row => grid.RowDefinitions[Grid.GetRow(strips[row])].Height.Value);
            if (sum <= 0)
                return;
            foreach (var row in rows)
                row.Weight = total * grid.RowDefinitions[Grid.GetRow(strips[row])].Height.Value / sum;
            SaveLayout();
        }
    }

    static void LimitRows(Grid grid)
    {
        var count = (grid.RowDefinitions.Count + 1) / 2;
        if (count == 0)
            return;
        var min = Math.Clamp((grid.Bounds.Height - 6 * (count - 1)) / count * .75, 0, 120);
        for (var i = 0; i < grid.RowDefinitions.Count; i += 2)
            grid.RowDefinitions[i].MinHeight = min;
    }
}
