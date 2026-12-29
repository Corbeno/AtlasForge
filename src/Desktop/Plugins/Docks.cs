using Avalonia;
using Avalonia.Controls;

namespace AtlasForge;

/// <summary>Workspace edges available for tabbed plugin panels.</summary>
public enum DockSide
{
    /// <summary>Before the map.</summary>
    Left,

    /// <summary>To the right of the map.</summary>
    Right,

    /// <summary>Below the map.</summary>
    Bottom,
}

internal readonly record struct DockDefaults(
    DockSide Side,
    bool Floating = false,
    Size? Size = null,
    Point? Position = null
);

public sealed partial class PluginBuilder
{
    internal readonly Dictionary<
        string,
        (
            string Title,
            DockDefaults Defaults,
            Func<Editor, Control> Build,
            int Order,
            bool InitiallyVisible,
            Action<Editor>? Close
        )?
    > Docks = new();

    /// <summary>Register a movable panel. Users can override its placement or reset to these defaults.</summary>
    /// <param name="id">Stable, plugin-prefixed ID used to remember placement.</param>
    /// <param name="title">Tab and floating window title.</param>
    /// <param name="side">Default dock edge, also used when a floating window returns to the editor.</param>
    /// <param name="build">Build an unattached control once per editor.</param>
    /// <param name="order">Lower values register first.</param>
    /// <param name="initiallyVisible">Show on first use. Later launches restore the user's visibility choice.</param>
    /// <param name="initiallyFloating">Open in a separate window by default.</param>
    /// <param name="floatingSize">Initial width and height in logical pixels.</param>
    /// <param name="floatingPosition">Initial offset in logical pixels from the editor client area's top left.</param>
    /// <param name="close">Optional action for the header close button. Hide the panel or update your plugin state here.</param>
    public void Dock(
        string id,
        string title,
        DockSide side,
        Func<Editor, Control> build,
        int order = 100,
        bool initiallyVisible = true,
        bool initiallyFloating = false,
        Size? floatingSize = null,
        Point? floatingPosition = null,
        Action<Editor>? close = null
    )
    {
        if (!Enum.IsDefined(side))
            throw new ArgumentOutOfRangeException(nameof(side));
        if (
            floatingSize is { } size
            && (
                !double.IsFinite(size.Width)
                || !double.IsFinite(size.Height)
                || size.Width <= 0
                || size.Height <= 0
            )
        )
            throw new ArgumentOutOfRangeException(nameof(floatingSize));
        if (floatingPosition is { } point && (!double.IsFinite(point.X) || !double.IsFinite(point.Y)))
            throw new ArgumentOutOfRangeException(nameof(floatingPosition));
        Docks[id] = (
            title,
            new(side, initiallyFloating, floatingSize, floatingPosition),
            build,
            order,
            initiallyVisible,
            close
        );
    }

    /// <summary>Suppress a previously registered tab.</summary>
    public void RemoveDock(string id) => Docks[id] = null;
}

partial class Editor
{
    const string InspectorId = "atlas.inspector";
    const string LayoutKey = "atlas.workspace";

    readonly Dictionary<DockSide, Grid> docks = [];
    readonly Dictionary<string, DockTab> tabs = [];
    readonly Grid workspace = new() { ColumnDefinitions = new("0,0,*,0,0"), RowDefinitions = new("*,0,0") };
    DockLayout layout = new([], []);

    Control DockWorkspace(Control map)
    {
        layout = DockLayout.Read(Preferences);
        // Keep the camera stable when the default inspector opens over the right edge.
        Grid.SetColumn(map, 2);
        Grid.SetColumnSpan(map, 3);
        Grid.SetColumn(mapControls, 2);
        workspace.Children.Add(map);
        workspace.Children.Add(mapControls);
        workspace.ColumnDefinitions[2].MinWidth = 300;
        workspace.RowDefinitions[0].MinHeight = 240;
        foreach (var side in Enum.GetValues<DockSide>())
        {
            var bottom = side == DockSide.Bottom;
            var strip = docks[side] = new Grid { IsVisible = false, ClipToBounds = true };
            strip.SizeChanged += (_, _) => LimitRows(strip);
            var splitter = new GridSplitter
            {
                ResizeDirection = bottom ? GridResizeDirection.Rows : GridResizeDirection.Columns,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch,
                Background = AtlasForge.Theme.Edge,
            };
            splitter.DragCompleted += (_, _) => SaveSize(side);
            splitter.AddHandler(
                KeyDownEvent,
                (_, e) =>
                {
                    if (
                        e.Key
                        is Avalonia.Input.Key.Left
                            or Avalonia.Input.Key.Right
                            or Avalonia.Input.Key.Up
                            or Avalonia.Input.Key.Down
                    )
                        SaveSize(side);
                },
                handledEventsToo: true
            );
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
            else
            {
                Grid.SetRowSpan(strip, 3);
                Grid.SetRowSpan(splitter, 3);
            }
            workspace.Children.Add(strip);
            workspace.Children.Add(splitter);
        }
        workspace.SizeChanged += (_, _) => LimitDocks();
        RegisterDock(
            InspectorId,
            "Inspector",
            new(DockSide.Right),
            sidebar,
            false,
            () =>
            {
                if (ApplyPendingEdits())
                    Select(null);
            },
            "Deselect"
        );
        foreach (var (owner, id, item) in plugins.Resolve(p => p.Docks).OrderBy(x => x.Item.Order))
            owner.Attempt("dock/" + id, () =>
                RegisterDock(
                    id,
                    item.Title,
                    item.Defaults,
                    item.Build(this),
                    layout.Visibility.GetValueOrDefault(id, item.InitiallyVisible),
                    item.Close == null ? null : () => owner.Attempt("close/" + id, () => item.Close(this))
                )
            );
        foreach (var (row, strip) in strips)
            if (
                row.Active is { } active
                && tabs.TryGetValue(active, out var entry)
                && strip.Items.Contains(entry)
            )
                strip.SelectedItem = entry;
        return workspace;
    }

    void RegisterDock(
        string id,
        string title,
        DockDefaults defaults,
        Control content,
        bool visible,
        Action? close,
        string? tip = null
    )
    {
        if (content == null || content.Parent != null || content is Window)
            throw new InvalidOperationException("Return an unattached control.");
        var header = Ui.Row(
            5,
            DockGrip(15, "Drag to float or dock · Hold Ctrl to keep floating"),
            Ui.T(title, 13, AtlasForge.Theme.Text, true)
        );
        var tab = new DockTab(id, title, defaults)
        {
            Header = header,
            Padding = new(9, 4),
            MinHeight = 36,
            Content = content,
            ContextMenu = DockMenu(id),
        };
        var detach = new MenuItem
        {
            Header = "Pop out",
            Icon = Ui.Icon("pop-out", AtlasForge.Theme.Muted, 15),
        };
        tab.ContextMenu.Opening += (_, _) =>
            detach.IsVisible = !floating.TryGetValue(id, out var host) || host.Strip.ItemCount > 1;
        detach.Click += (_, _) => PopOut(id);
        tab.ContextMenu.Items.Add(detach);
        if (close != null)
        {
            tip ??= "Close " + title;
            var button = Ui.Btn("", close, "close", tip, flat: true);
            button.Padding = new(5);
            button.MinHeight = 26;
            button.CornerRadius = new(4);
            button.Margin = new(0, 5, 6, 5);
            button.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
            button.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
            Avalonia.Automation.AutomationProperties.SetName(button, tip);
            tab.CloseButton = button;
        }
        EnableDockDrag(id, tab);
        tabs.Add(id, tab);
        if (visible)
            ShowDock(id, true, false);
    }

    ContextMenu DockMenu(string id)
    {
        var menu = new ContextMenu();
        foreach (var target in docks.Keys)
        {
            var move = new MenuItem { Header = "Move to " + target };
            move.Click += (_, _) => MoveDock(id, target);
            menu.Items.Add(move);
        }
        return menu;
    }

    void SaveSize(DockSide side)
    {
        var size =
            side == DockSide.Bottom
                ? workspace.RowDefinitions[2].Height
                : workspace.ColumnDefinitions[side == DockSide.Left ? 0 : 4].Width;
        if (!size.IsAbsolute || size.Value <= 0)
            return;
        layout.Sizes[side] = size.Value;
        SetPreference(LayoutKey, layout);
        LimitDocks();
    }

    void LimitDocks()
    {
        if (workspace.Bounds.Width <= 0)
            return;
        var left = workspace.ColumnDefinitions[0];
        var right = workspace.ColumnDefinitions[4];
        var available = Math.Max(0, workspace.Bounds.Width - 310);
        var leftWidth = Math.Clamp(
            left.Width.Value,
            left.MinWidth,
            Math.Max(left.MinWidth, available - right.MinWidth)
        );
        right.MaxWidth = Math.Max(right.MinWidth, available - leftWidth);
        left.MaxWidth = Math.Max(
            left.MinWidth,
            available - Math.Clamp(right.Width.Value, right.MinWidth, right.MaxWidth)
        );
        workspace.RowDefinitions[2].MaxHeight = Math.Max(160, workspace.Bounds.Height - 245);
    }

    void LayoutDock(DockSide side)
    {
        var show = ArrangeRows(side);
        var size = show ? layout.Size(side) : 0;
        if (side == DockSide.Bottom)
        {
            workspace.RowDefinitions[1].Height = new(show ? 5 : 0);
            var row = workspace.RowDefinitions[2];
            row.MinHeight = show ? 160 : 0;
            row.Height = new(size);
        }
        else
        {
            int col = side == DockSide.Left ? 0 : 4;
            var column = workspace.ColumnDefinitions[col];
            column.MinWidth =
                !show ? 0
                : VisibleRows(side).Any(row => strips[row].Items.Contains(tabs[InspectorId])) ? 318
                : 280;
            column.Width = new(size);
            workspace.ColumnDefinitions[col == 0 ? 1 : 3].Width = new(show ? 5 : 0);
        }
        LimitDocks();
    }

    /// <summary>True for the selected tab in a docked or floating group.</summary>
    public bool IsDockActive(string id) =>
        tabs.TryGetValue(id, out var entry)
        && (
            floating.TryGetValue(id, out var host) && host.Strip.SelectedItem == entry
            || strips.TryGetValue(layout.RowFor(id, layout.Position(id, entry.Defaults.Side)), out var strip)
                && strip.SelectedItem == entry
        );

    /// <summary>Show and select a panel or hide it without discarding its content. Restores visibility on launch. Returns false for an unknown ID.</summary>
    public bool SetDockVisible(string id, bool visible)
    {
        if (!ShowDock(id, visible, true))
            return false;
        if (id != InspectorId)
            layout.Visibility[id] = visible;
        SaveDockSession();
        return true;
    }

    void SaveDockSession()
    {
        foreach (var (row, strip) in strips)
            if (strip.SelectedItem is DockTab { Id: var id } && id != InspectorId)
                row.Active = id;
        SetPreference(LayoutKey, layout);
    }

    bool ShowDock(string id, bool visible, bool select)
    {
        if (!tabs.TryGetValue(id, out var entry))
            return false;
        if (layout.IsFloating(id, entry.Defaults))
        {
            if (visible)
                ShowFloating(id, select);
            else
                CloseFloating(id);
            return true;
        }
        var side = layout.Position(id, entry.Defaults.Side);
        var strip = StripFor(id, side);
        if (visible)
            strip.ShowTab(entry, layout.RowFor(id, side), select);
        else
            strip.Items.Remove(entry);
        LayoutDock(side);
        return true;
    }

    /// <summary>Move and select a tab. The new edge is remembered across launches.</summary>
    public bool MoveDock(string id, DockSide side) => PlaceDock(id, side, null);

    bool PlaceDock(string id, DockSide side, DockTarget? target)
    {
        if (!tabs.TryGetValue(id, out var entry) || !docks.ContainsKey(side))
            return false;
        var previous = layout.Position(id, entry.Defaults.Side);
        var detached = layout.IsFloating(id, entry.Defaults);
        if (detached)
        {
            layout.Floating.Remove(id);
            CloseFloating(id);
            layout.LeaveFloatingGroup(id);
        }
        if (previous != side || detached || target != null)
        {
            StripFor(id, previous).Items.Remove(entry);
            if (previous != side || target?.Row != null)
                PlaceRow(id, previous, side, target);
            LayoutDock(previous);
            layout.Positions[id] = side;
        }
        return SetDockVisible(id, true);
    }

    internal void ResetDocks()
    {
        var visible = tabs.Where(x =>
                floating.ContainsKey(x.Key)
                || pendingWindows.Contains(x.Key)
                || strips.TryGetValue(
                    layout.RowFor(x.Key, layout.Position(x.Key, x.Value.Defaults.Side)),
                    out var strip
                ) && strip.Items.Contains(x.Value)
            )
            .Select(x => x.Key)
            .ToArray();
        var active = visible.Where(IsDockActive).ToArray();
        var defaults = new DockLayout([], []) { Visibility = layout.Visibility };
        // Reinsert siblings in registration order without detaching a focused home tab.
        foreach (var id in visible)
        {
            CloseFloating(id);
            var entry = tabs[id];
            var side = layout.Position(id, entry.Defaults.Side);
            var row = layout.RowFor(id, side);
            if (!entry.Defaults.Floating)
                defaults.Stack(entry.Defaults.Side)[0].Panels.Add(id);
            if (!row.Home || !active.Contains(id) || entry.Defaults.Side != side || entry.Defaults.Floating)
                StripFor(id, side).Items.Remove(entry);
        }
        foreach (var (side, grid) in docks)
        {
            foreach (var row in layout.Stack(side))
            {
                if (!strips.Remove(row, out var strip))
                    continue;
                if (row.Home)
                    strips[defaults.Stack(side)[0]] = strip;
                else
                {
                    grid.Children.Remove(strip.CloseHost);
                    grid.Children.Remove(strip);
                }
            }
        }
        layout = defaults;
        foreach (var side in docks.Keys)
            LayoutDock(side);
        foreach (var id in visible)
            ShowDock(id, true, active.Contains(id));
        foreach (var rows in defaults.Rows.Values)
            rows[0].Panels.Clear();
        SaveDockSession();
    }
}
