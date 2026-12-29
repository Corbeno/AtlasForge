using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

internal sealed partial class DockController
{
    sealed class FloatingHost(
        Window window,
        DockStrip strip,
        TabGroup group,
        Canvas guides,
        Action<DockTarget?> preview
    )
    {
        public Window Window => window;
        public DockStrip Strip => strip;
        public TabGroup Group => group;
        public Canvas Guides => guides;
        public Action<DockTarget?> Preview => preview;
        public FloatingBounds Bounds =>
            new(window.Position.X, window.Position.Y, window.ClientSize.Width, window.ClientSize.Height);
    }

    readonly Dictionary<string, FloatingHost> floating = [];
    readonly List<FloatingHost> floatingOrder = [];
    readonly HashSet<string> pendingWindows = [];

    void PopOut(string id, PixelPoint? position = null)
    {
        if (floating.TryGetValue(id, out var host))
        {
            var bounds = host.Bounds;
            var point = position ?? new PixelPoint(bounds.X + 24, bounds.Y + 24);
            CloseFloating(id);
            layout.LeaveFloatingGroup(id);
            layout.Floating[id] = bounds with { X = point.X, Y = point.Y };
            ShowFloating(id);
            if (position == null)
                SaveDockSession();
            return;
        }
        var entry = tabs[id];
        var side = layout.Position(id, entry.Defaults.Side);
        var strip = StripFor(id, side);
        var origin = position
            ?? (
                entry.Defaults.Position is { } offset
                    ? editor.PointToScreen(offset)
                    : strip.PointToScreen(new Point(24, 24))
            );
        var size = entry.Defaults.Size
            ?? new Size(Math.Clamp(strip.Bounds.Width, 360, 600), Math.Clamp(strip.Bounds.Height, 420, 760));
        layout.Floating[id] = new(origin.X, origin.Y, size.Width, size.Height);
        strip.Items.Remove(entry);
        LayoutDock(side);
        ShowFloating(id);
        if (position == null)
            SaveLayout();
    }

    void CloseFloating(string id)
    {
        pendingWindows.Remove(id);
        if (!floating.Remove(id, out var host))
            return;
        host.Strip.Items.Remove(tabs[id]);
        if (host.Strip.ItemCount == 0)
            host.Window.Close();
    }

    void AttachFloating(string id, FloatingHost host, bool select = true)
    {
        floating[id] = host;
        host.Strip.ShowTab(tabs[id], host.Group, select);
    }

    void JoinFloating(string id, FloatingHost host, TabInsertion? slot)
    {
        if (floating.GetValueOrDefault(id) != host)
        {
            CloseFloating(id);
            if (layout.FloatingGroup(id) != host.Group)
                layout.LeaveFloatingGroup(id);
        }
        else
            host.Strip.Items.Remove(tabs[id]);
        var group = host.Group;
        if (slot != null)
            group.InsertTab(id, host.Strip.PanelIds, slot.Anchor, slot.Before);
        else if (!group.Panels.Contains(id))
            group.Panels.Add(id);
        if (!layout.FloatingGroups.Contains(group))
            layout.FloatingGroups.Add(group);
        foreach (var member in group.Panels)
            layout.Floating[member] = host.Bounds;
        AttachFloating(id, host);
        host.Window.Activate();
        SaveDockSession();
    }

    static void AddResizeEdges(Window window, Grid root)
    {
        void Edge(WindowEdge edge, HorizontalAlignment x, VerticalAlignment y, StandardCursorType cursor)
        {
            var corner = x != HorizontalAlignment.Stretch && y != VerticalAlignment.Stretch;
            var grip = new Border
            {
                HorizontalAlignment = x,
                VerticalAlignment = y,
                Width =
                    x == HorizontalAlignment.Stretch ? double.NaN
                    : corner ? 9
                    : 4,
                Height =
                    y == VerticalAlignment.Stretch ? double.NaN
                    : corner ? 9
                    : 4,
                Background = Brushes.Transparent,
                Cursor = new Cursor(cursor),
            };
            grip.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed)
                    return;
                window.BeginResizeDrag(edge, e);
                e.Handled = true;
            };
            Grid.SetRowSpan(grip, 2);
            root.Children.Add(grip);
        }
        Edge(
            WindowEdge.North,
            HorizontalAlignment.Stretch,
            VerticalAlignment.Top,
            StandardCursorType.SizeNorthSouth
        );
        Edge(
            WindowEdge.South,
            HorizontalAlignment.Stretch,
            VerticalAlignment.Bottom,
            StandardCursorType.SizeNorthSouth
        );
        Edge(
            WindowEdge.West,
            HorizontalAlignment.Left,
            VerticalAlignment.Stretch,
            StandardCursorType.SizeWestEast
        );
        Edge(
            WindowEdge.East,
            HorizontalAlignment.Right,
            VerticalAlignment.Stretch,
            StandardCursorType.SizeWestEast
        );
        Edge(
            WindowEdge.NorthWest,
            HorizontalAlignment.Left,
            VerticalAlignment.Top,
            StandardCursorType.TopLeftCorner
        );
        Edge(
            WindowEdge.NorthEast,
            HorizontalAlignment.Right,
            VerticalAlignment.Top,
            StandardCursorType.TopRightCorner
        );
        Edge(
            WindowEdge.SouthWest,
            HorizontalAlignment.Left,
            VerticalAlignment.Bottom,
            StandardCursorType.BottomLeftCorner
        );
        Edge(
            WindowEdge.SouthEast,
            HorizontalAlignment.Right,
            VerticalAlignment.Bottom,
            StandardCursorType.BottomRightCorner
        );
    }

    void ShowFloating(string id, bool select = true)
    {
        if (!opened)
        {
            pendingWindows.Add(id);
            return;
        }
        pendingWindows.Remove(id);
        if (floating.TryGetValue(id, out var existing))
        {
            if (select)
            {
                existing.Strip.SelectedItem = tabs[id];
                existing.Window.Activate();
            }
            return;
        }
        var group = layout.FloatingGroup(id) ?? new TabGroup { Panels = [id] };
        if (floatingOrder.FirstOrDefault(host => host.Group == group) is { } shared)
        {
            AttachFloating(id, shared, select);
            return;
        }
        var entry = tabs[id];
        if (!layout.Floating.TryGetValue(id, out var saved))
        {
            var position = editor.PointToScreen(entry.Defaults.Position ?? new Point(48, 80));
            var size = entry.Defaults.Size ?? new Size(UiMetrics.InspectorWidth, 560);
            saved = new(position.X, position.Y, size.Width, size.Height);
        }
        var origin = new PixelPoint(saved.X, saved.Y);
        var screen = editor.Screens.ScreenFromPoint(origin)
            ?? editor.Screens.ScreenFromWindow(editor)
            ?? editor.Screens.Primary;
        if (screen != null && !PluginHost.Args.Contains("--smoke"))
            saved = saved.Fit(screen.WorkingArea, screen.Scaling);

        var strip = CreateStrip(28);
        strip.CloseHost.Height = 36;
        var guides = new Canvas { IsHitTestVisible = false };
        var title = Ui.T(entry.Title, 13, Palette.Text, true);
        var caption = Ui.Row(6, DockGrip(16, "Drag to move or dock · Hold Ctrl to keep floating"), title);
        var move = new Border
        {
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.SizeAll),
            Child = Ui.Icon("move-window", Palette.Muted, 15),
        };
        ToolTip.SetTip(move, "Move the whole window");
        var handle = new Border
        {
            Height = 36,
            VerticalAlignment = VerticalAlignment.Top,
            Background = Palette.Base,
            Name = "FloatingHeader",
            Focusable = true,
        };
        // Keep the compact single-panel caption until there's another tab to place.
        void UpdateCaption()
        {
            var multiple = strip.ItemCount > 1 || guides.Children.Count > 0;
            handle.HorizontalAlignment = multiple ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            handle.Width = multiple ? 28 : double.NaN;
            handle.Padding = multiple ? default : new Thickness(10, 0, 36, 0);
            handle.Child = multiple ? move : caption;
            handle.BorderBrush = Palette.Edge;
            handle.BorderThickness = multiple ? new Thickness(0, 0, 1, 0) : new Thickness(0, 0, 0, 1);
        }
        strip.Items.CollectionChanged += (_, _) => UpdateCaption();
        guides.Children.CollectionChanged += (_, _) => UpdateCaption();
        void Preview(DockTarget? target)
        {
            title.Foreground = target == null ? Palette.Text : Palette.Mint;
            title.Text =
                target?.Insertion is { } slot
                    ? (slot.Before ? "Insert before " : "Insert after ") + tabs[slot.Anchor].Title
                : target == null ? tabs[group.Active ?? id].Title
                : "Release to " + target.Label.ToLowerInvariant();
        }
        handle.PointerEntered += (_, _) => handle.Background = Palette.Raised;
        handle.PointerExited += (_, _) => handle.Background = Palette.Base;
        var root = new Grid { Children = { strip, handle, strip.CloseHost, guides } };
        var window = new Window
        {
            Title = entry.Title + " · AtlasForge",
            Background = Palette.Panel,
            Foreground = Palette.Text,
            FontSize = editor.FontSize,
            SystemDecorations = SystemDecorations.None,
            ShowInTaskbar = false,
            ShowActivated = false,
            MinWidth = 330,
            MinHeight = 280,
            Width = saved.Width,
            Height = saved.Height,
            Position = new PixelPoint(saved.X, saved.Y),
            Content = new Border
            {
                BorderThickness = new(1),
                BorderBrush = Palette.Edge,
                Child = root,
            },
        };
        var host = new FloatingHost(window, strip, group, guides, Preview);
        floatingOrder.Add(host);
        window.Activated += (_, _) =>
        {
            floatingOrder.Remove(host);
            floatingOrder.Add(host);
        };
        strip.SelectionChanged += (_, e) =>
        {
            if (e.Source != strip || strip.SelectedItem is not DockTab { Id: var active })
                return;
            group.Active = active;
            title.Text = tabs[active].Title;
            window.Title = tabs[active].Title + " · AtlasForge";
            handle.ContextMenu = DockMenu(active);
            Avalonia.Automation.AutomationProperties.SetName(handle, "Move " + tabs[active].Title);
        };
        EnableDockDrag(id, handle, host);
        AttachFloating(id, host);
        AddResizeEdges(window, root);
        var save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        save.Tick += (_, _) =>
        {
            save.Stop();
            SaveLayout();
        };
        void Remember()
        {
            if (window.WindowState != WindowState.Normal || strip.ItemCount == 0 || !window.IsVisible)
                return;
            foreach (var member in group.Panels)
                layout.Floating[member] = host.Bounds;
            save.Stop();
            if (drag == null)
                save.Start();
        }
        var returnToDock = false;
        window.Closing += (_, e) => returnToDock = e.CloseReason == WindowCloseReason.WindowClosing;
        window.Closed += (_, _) =>
        {
            save.Stop();
            floatingOrder.Remove(host);
            var members = strip.PanelIds.ToArray();
            foreach (var member in members)
                floating.Remove(member);
            strip.Items.Clear();
            strip.CloseHost.Child = null;
            if (returnToDock)
                foreach (var member in members)
                    MoveDock(member, layout.Position(member, tabs[member].Defaults.Side));
            if (members.Length > 0)
                SaveLayout();
        };
        window.Show(editor);
        window.PositionChanged += (_, _) => Remember();
        window.SizeChanged += (_, _) => Remember();
    }
}
