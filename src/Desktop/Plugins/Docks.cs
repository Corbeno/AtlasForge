using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;

namespace AtlasForge;

/// <summary>Workspace edges available for tabbed plugin panels.</summary>
public enum DockSide
{
    /// <summary>Before the map.</summary>
    Left,

    /// <summary>After the inspector.</summary>
    Right,

    /// <summary>Below the map.</summary>
    Bottom,
}

public sealed partial class PluginBuilder
{
    internal readonly Dictionary<
        string,
        (
            string Title,
            DockSide Side,
            Func<Editor, Control> Build,
            int Order,
            bool InitiallyVisible,
            bool HideSingleTab
        )?
    > Docks = new();

    /// <summary>Build a resizable workspace tab. Set initiallyVisible to false to open it later with SetDockVisible.</summary>
    public void Dock(
        string id,
        string title,
        DockSide side,
        Func<Editor, Control> build,
        int order = 100,
        bool initiallyVisible = true,
        bool hideSingleTab = false
    ) => Docks[id] = (title, side, build, order, initiallyVisible, hideSingleTab);

    /// <summary>Suppress a previously registered tab.</summary>
    public void RemoveDock(string id) => Docks[id] = null;
}

partial class Editor
{
    readonly Dictionary<DockSide, TabControl> docks = new();
    readonly Dictionary<string, (DockSide Side, TabItem Tab)> tabs = new();
    readonly Dictionary<DockSide, GridLength> dockSizes = new();
    readonly HashSet<TabItem> hideSingleTabs = [];
    Grid? workspace;

    Control DockWorkspace(Control map)
    {
        var items = plugins.Resolve(p => p.Docks).OrderBy(x => x.Item.Order).ToArray();
        if (items.Length == 0)
            return map;
        workspace = new Grid { ColumnDefinitions = new("0,0,*,0,0"), RowDefinitions = new("*,0,0") };
        workspace.ColumnDefinitions[2].MinWidth = 640;
        Grid.SetColumn(map, 2);
        workspace.Children.Add(map);
        foreach (var side in Enum.GetValues<DockSide>())
        {
            var bottom = side == DockSide.Bottom;
            var strip = docks[side] = new TabControl { IsVisible = false };
            strip.ItemsPanel = new FuncTemplate<Panel?>(() =>
                new StackPanel { Orientation = Orientation.Horizontal, IsVisible = ShowHeaders(strip) }
            );
            var splitter = new GridSplitter
            {
                ResizeDirection = bottom ? GridResizeDirection.Rows : GridResizeDirection.Columns,
                Background = AtlasForge.Theme.Edge,
            };
            Grid.SetColumn(
                strip,
                side == DockSide.Left ? 0
                    : bottom ? 2
                    : 4
            );
            Grid.SetColumn(
                splitter,
                side == DockSide.Left ? 1
                    : bottom ? 2
                    : 3
            );
            if (bottom)
            {
                Grid.SetRow(strip, 2);
                Grid.SetRow(splitter, 1);
            }
            workspace.Children.Add(strip);
            workspace.Children.Add(splitter);
        }
        foreach (var (owner, id, item) in items)
        {
            owner.Attempt("dock/" + id, () =>
            {
                var menu = new ContextMenu();
                foreach (var side in docks.Keys)
                {
                    var move = new MenuItem { Header = "Move to " + side };
                    move.Click += (_, _) => MoveDock(id, side);
                    menu.Items.Add(move);
                }
                var header = Ui.T(item.Title);
                header.ContextMenu = menu;
                var content = item.Build(this);
                if (content == null || content.Parent != null || content is Window)
                    throw new InvalidOperationException("Return an unattached control.");
                var tab = new TabItem { Header = header, Content = content };
                if (item.HideSingleTab)
                    hideSingleTabs.Add(tab);
                tabs[id] = (item.Side, tab);
                if (item.InitiallyVisible)
                {
                    docks[item.Side].Items.Add(tab);
                    LayoutDock(item.Side);
                }
            });
        }
        return workspace;
    }

    bool ShowHeaders(TabControl strip) =>
        strip.Items.Count != 1 || !hideSingleTabs.Contains((TabItem)strip.Items[0]!);

    void LayoutDock(DockSide side)
    {
        var strip = docks[side];
        if (strip.ItemsPanelRoot is { } headers)
            headers.IsVisible = ShowHeaders(strip);
        var show = strip.Items.Count != 0;
        if (strip.IsVisible == show)
            return;
        strip.IsVisible = show;
        if (side == DockSide.Bottom)
        {
            workspace!.RowDefinitions[1].Height = new(show ? 5 : 0);
            var row = workspace.RowDefinitions[2];
            if (!show)
                dockSizes[side] = row.Height;
            row.Height = show ? dockSizes.GetValueOrDefault(side, new GridLength(200)) : new(0);
        }
        else
        {
            int col = side == DockSide.Left ? 0 : 4;
            var column = workspace!.ColumnDefinitions[col];
            column.MinWidth = show && side == DockSide.Left ? 280 : 0;
            if (!show)
                dockSizes[side] = column.Width;
            column.Width = show ? dockSizes.GetValueOrDefault(side, new GridLength(320)) : new(0);
            workspace.ColumnDefinitions[col == 0 ? 1 : 3].Width = new(show ? 5 : 0);
        }
    }

    /// <summary>Show and select a dock tab or hide it without discarding its content. Returns false for an unknown ID.</summary>
    public bool SetDockVisible(string id, bool visible)
    {
        if (!tabs.TryGetValue(id, out var entry))
            return false;
        var strip = docks[entry.Side];
        if (visible)
        {
            if (!strip.Items.Contains(entry.Tab))
                strip.Items.Add(entry.Tab);
            strip.SelectedItem = entry.Tab;
        }
        else
            strip.Items.Remove(entry.Tab);
        LayoutDock(entry.Side);
        return true;
    }

    /// <summary>Move and select an existing tab. Returns false for a missing tab or edge.</summary>
    public bool MoveDock(string id, DockSide side)
    {
        if (!tabs.TryGetValue(id, out var entry) || !docks.ContainsKey(side))
            return false;
        if (entry.Side != side)
        {
            docks[entry.Side].Items.Remove(entry.Tab);
            LayoutDock(entry.Side);
            tabs[id] = (side, entry.Tab);
        }
        return SetDockVisible(id, true);
    }
}
