using Avalonia.Controls;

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
        (string Title, DockSide Side, Func<Editor, Control> Build, int Order)?
    > Docks = new();

    /// <summary>Build a resizable workspace tab. Right-click its title to move it between edges.</summary>
    public void Dock(string id, string title, DockSide side, Func<Editor, Control> build, int order = 100) =>
        Docks[id] = (title, side, build, order);

    /// <summary>Suppress a previously registered tab.</summary>
    public void RemoveDock(string id) => Docks[id] = null;
}

partial class Editor
{
    readonly Dictionary<DockSide, TabControl> docks = new();
    readonly Dictionary<string, (DockSide Side, TabItem Tab)> tabs = new();
    Grid? workspace;

    Control DockWorkspace(Control map)
    {
        var items = plugins.Resolve(p => p.Docks).OrderBy(x => x.Item.Order).ToArray();
        if (items.Length == 0)
            return map;
        workspace = new Grid { ColumnDefinitions = new("0,0,*,0,0"), RowDefinitions = new("*,0,0") };
        Grid.SetColumn(map, 2);
        workspace.Children.Add(map);
        foreach (var side in Enum.GetValues<DockSide>())
        {
            var bottom = side == DockSide.Bottom;
            var strip = docks[side] = new TabControl { IsVisible = false };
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
                tabs[id] = (item.Side, tab);
                docks[item.Side].Items.Add(tab);
                LayoutDock(item.Side);
            });
        }
        return workspace;
    }

    void LayoutDock(DockSide side)
    {
        var strip = docks[side];
        var show = strip.Items.Count != 0;
        if (strip.IsVisible == show)
            return;
        strip.IsVisible = show;
        if (side == DockSide.Bottom)
        {
            workspace!.RowDefinitions[1].Height = new(show ? 5 : 0);
            workspace.RowDefinitions[2].Height = new(show ? 200 : 0);
        }
        else
        {
            int col = side == DockSide.Left ? 0 : 4;
            workspace!.ColumnDefinitions[col].Width = new(show ? 260 : 0);
            workspace.ColumnDefinitions[col == 0 ? 1 : 3].Width = new(show ? 5 : 0);
        }
    }

    /// <summary>Move and select an existing tab. Returns false for a missing tab or edge.</summary>
    public bool MoveDock(string id, DockSide side)
    {
        if (!tabs.TryGetValue(id, out var entry) || !docks.TryGetValue(side, out var target))
            return false;
        if (entry.Side != side)
        {
            docks[entry.Side].Items.Remove(entry.Tab);
            LayoutDock(entry.Side);
            tabs[id] = (side, entry.Tab);
            target.Items.Add(entry.Tab);
            LayoutDock(side);
        }
        target.SelectedItem = entry.Tab;
        return true;
    }
}
