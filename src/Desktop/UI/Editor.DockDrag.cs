using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace AtlasForge;

partial class Editor
{
    Action? cancelDockDrag;
    readonly List<(Rect Bounds, DockTarget Target, Border Guide)> targets = [];

    enum DockDrop
    {
        Tab,
        Above,
        Below,
    }

    sealed record TabInsertion(string Anchor, bool Before);

    sealed record DockTarget(
        DockSide? Side,
        DockRow? Row = null,
        DockDrop Drop = DockDrop.Tab,
        TabInsertion? Insertion = null,
        FloatingHost? Floating = null
    )
    {
        public string Label =>
            Drop switch
            {
                DockDrop.Above => "Stack above",
                DockDrop.Below => "Stack below",
                _ => Row == null && Side is { } side
                    ? "Dock " + side.ToString().ToLowerInvariant()
                    : "Add tab",
            };
    }

    static TabInsertion? TabSlot(DockStrip strip, Point point, Visual relativeTo)
    {
        TabInsertion? result = null;
        var closest = double.PositiveInfinity;
        if (strip.ItemsPanelRoot?.TranslatePoint(default, relativeTo) is not { } origin)
            return null;
        foreach (var tab in strip.Tabs)
        {
            // Hit-test the original slots so a sliding neighbor cannot flip the target back.
            var bounds = tab.Bounds.Translate(new Vector(origin.X, origin.Y));
            // Stay on the pointer's line even when the last line has only one tab.
            if (point.Y < bounds.Top || point.Y >= bounds.Bottom)
                continue;
            var distance = Math.Abs(point.X - Math.Clamp(point.X, bounds.Left, bounds.Right));
            if (distance >= closest)
                continue;
            closest = distance;
            result = new(tab.Id, point.X < bounds.Center.X);
        }
        return result;
    }

    // Preview the new order without reparenting the selected content or saving a partial drag.
    sealed class TabReorderPreview
    {
        readonly DockTab dragged;
        readonly List<DockTab> tabs;
        readonly int originalIndex;
        readonly Panel headers;
        readonly Size size;
        readonly Border? gap;
        public DockStrip Strip { get; }
        readonly TranslateTransform follow = new();

        public TabReorderPreview(DockStrip strip, DockTab dragged, Canvas? overlay = null)
        {
            Strip = strip;
            this.dragged = dragged;
            tabs = strip.Tabs.ToList();
            originalIndex = overlay == null ? tabs.IndexOf(dragged) : tabs.Count;
            headers = strip.ItemsPanelRoot!;
            if (overlay == null)
            {
                size = dragged.Bounds.Size;
                dragged.ZIndex = 10;
                dragged.Background = AtlasForge.Theme.Raised;
                dragged.RenderTransform = follow;
            }
            else
            {
                // A panel that started floating may never have had a laid-out tab.
                var header = (Control)dragged.Header!;
                header.Measure(Size.Infinity);
                size = new(
                    header.DesiredSize.Width + dragged.Padding.Left + dragged.Padding.Right,
                    dragged.MinHeight
                );
                gap = new Border
                {
                    Width = Math.Min(size.Width, headers.Bounds.Width),
                    Height = size.Height,
                    Background = AtlasForge.Theme.Mint,
                    Opacity = .25,
                    CornerRadius = new(4),
                };
                overlay.Children.Add(gap);
            }
            foreach (var tab in tabs)
                if (tab != dragged)
                    tab.RenderTransform = new TranslateTransform
                    {
                        Transitions = new Transitions
                        {
                            Slide(TranslateTransform.XProperty),
                            Slide(TranslateTransform.YProperty),
                        },
                    };
        }

        static DoubleTransition Slide(AvaloniaProperty property) =>
            new()
            {
                Property = property,
                Duration = TimeSpan.FromMilliseconds(110),
                Easing = new CubicEaseOut(),
            };

        public void Move(Vector delta, TabInsertion? slot)
        {
            var width = headers.Bounds.Width;
            var bounds = dragged.Bounds;
            follow.X = Math.Clamp(delta.X, -bounds.Left, Math.Max(-bounds.Left, width - bounds.Right));
            var anchor = slot == null ? null : tabs.Find(t => t.Id == slot.Anchor);
            follow.Y = anchor == null ? 0 : anchor.Bounds.Top - bounds.Top;
            tabs.Remove(dragged);
            var index = anchor == null ? originalIndex : tabs.IndexOf(anchor) + (slot!.Before ? 0 : 1);
            tabs.Insert(index, dragged);

            // Reserve the dragged tab's width and flow the others around the gap.
            double x = 0;
            double y = 0;
            double height = 0;
            foreach (var tab in tabs)
            {
                var item = tab == dragged ? size : tab.Bounds.Size;
                if (x > 0 && x + item.Width > width)
                {
                    x = 0;
                    y += height;
                    height = 0;
                }
                if (
                    tab == dragged
                    && gap?.Parent is Canvas canvas
                    && headers.TranslatePoint(new(x, y), canvas) is { } origin
                )
                {
                    Canvas.SetLeft(gap, origin.X);
                    Canvas.SetTop(gap, origin.Y);
                }
                else if (tab != dragged && tab.RenderTransform is TranslateTransform offset)
                {
                    offset.X = x - tab.Bounds.Left;
                    offset.Y = y - tab.Bounds.Top;
                }
                x += item.Width;
                height = Math.Max(height, item.Height);
            }
        }

        public void Clear()
        {
            foreach (var tab in tabs)
                tab.ClearValue(RenderTransformProperty);
            if (gap?.Parent is Canvas canvas)
                canvas.Children.Remove(gap);
            else
            {
                dragged.ClearValue(ZIndexProperty);
                dragged.ClearValue(BackgroundProperty);
            }
        }
    }

    internal static Rect DockArea(Size size, DockSide side, double left, double right)
    {
        if (left == 0)
            left = Math.Min(size.Width * .25, (size.Width - right) / 2);
        if (right == 0)
            right = Math.Min(size.Width * .25, (size.Width - left) / 2);
        return side switch
        {
            DockSide.Left => new(0, 0, left, size.Height),
            DockSide.Right => new(size.Width - right, 0, right, size.Height),
            _ => new(left, size.Height * .70, size.Width - left - right, size.Height * .30),
        };
    }

    Canvas BuildDockGuides()
    {
        // Measure the remaining groups after removing the dragged tab.
        workspace.UpdateLayout();
        var guides = new Canvas { IsHitTestVisible = false, ZIndex = 10 };
        Grid.SetColumnSpan(guides, 5);
        Grid.SetRowSpan(guides, 3);
        workspace.Children.Add(guides);
        double WidthOf(DockSide side) => docks[side].IsVisible ? docks[side].Bounds.Width : 0;
        foreach (var side in docks.Keys)
        {
            var area = DockArea(workspace.Bounds.Size, side, WidthOf(DockSide.Left), WidthOf(DockSide.Right));
            var rows = VisibleRows(side).ToArray();
            if (rows.Length == 0)
            {
                Add(area, new(side));
                continue;
            }
            for (var i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                var strip = strips[row];
                var bounds = new Rect(
                    strip.TranslatePoint(default, workspace) ?? strip.Bounds.Position,
                    strip.Bounds.Size
                );
                // Include wrapped tabs, but keep the divider in the preceding stack target.
                var header = Math.Min(bounds.Height, strip.ItemsPanelRoot?.Bounds.Height ?? 36);
                var body = bounds.Top + header;
                Add(new(bounds.X, bounds.Top, bounds.Width, header), new(side, row));
                if (side == DockSide.Bottom)
                {
                    Add(new(bounds.X, body, bounds.Width, bounds.Bottom - body), new(side));
                    continue;
                }
                var middle = body + (bounds.Height - header) / 2;
                var bottom = i + 1 == rows.Length ? area.Bottom : strips[rows[i + 1]].Bounds.Top;
                Add(new(area.X, body, area.Width, middle - body), new(side, row, DockDrop.Above));
                Add(new(area.X, middle, area.Width, bottom - middle), new(side, row, DockDrop.Below));
            }
        }

        return guides;

        void Add(Rect bounds, DockTarget target)
        {
            var guide = new Border
            {
                Width = Math.Max(0, bounds.Width - 8),
                Height = Math.Max(0, bounds.Height - 6),
                CornerRadius = new(5),
                BorderThickness = new(2),
                Child = target is { Row: not null, Drop: DockDrop.Tab }
                    ? null
                    : new Border
                    {
                        Background = AtlasForge.Theme.Panel,
                        CornerRadius = new(4),
                        Padding = new(12, 4),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = Ui.T(target.Label, 13, AtlasForge.Theme.Text, true),
                    },
            };
            Canvas.SetLeft(guide, bounds.X + 4);
            Canvas.SetTop(guide, bounds.Y + 3);
            guides.Children.Add(guide);
            if (target is { Row: not null, Drop: DockDrop.Tab })
                targets.Insert(0, (bounds, target, guide));
            else
                targets.Add((bounds, target, guide));
        }
    }

    void PreviewDock(DockTarget? selected)
    {
        foreach (var (_, target, guide) in targets)
        {
            var brush = target == selected ? AtlasForge.Theme.Mint : AtlasForge.Theme.Muted;
            if (guide.BorderBrush == brush)
                continue;
            guide.BorderBrush = brush;
            guide.Background = new SolidColorBrush(
                Color.Parse(target == selected ? "#5060E2BF" : "#40151F2B")
            );
        }
    }

    static Border DockGrip(int size, string tip)
    {
        var grip = new Border
        {
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.SizeAll),
            Child = Ui.Icon("grip", AtlasForge.Theme.Muted, size),
        };
        ToolTip.SetTip(grip, tip);
        return grip;
    }

    void EnableDockDrag(string id, Control handle, FloatingHost? host = null)
    {
        handle.AddHandler(
            PointerPressedEvent,
            (_, e) =>
            {
                if (
                    cancelDockDrag != null
                    || e.GetCurrentPoint(handle).Properties.PointerUpdateKind
                        != PointerUpdateKind.LeftButtonPressed
                )
                    return;
                if (handle is TabItem tab)
                    tab.IsSelected = true;
                handle.Focus();
                BeginDockDrag(host?.Group.Active ?? id, handle, e);
                e.Handled = true;
            },
            RoutingStrategies.Tunnel
        );
    }

    DockTarget? FindDockTarget(PixelPoint screen, FloatingHost dragged, KeyModifiers modifiers)
    {
        if (modifiers.HasFlag(KeyModifiers.Control))
            return null;
        for (var i = floatingOrder.Count - 1; i >= 0; i--)
        {
            var host = floatingOrder[i];
            if (host == dragged || !host.Window.IsVisible || host.Window.WindowState == WindowState.Minimized)
                continue;
            var local = host.Window.PointToClient(screen);
            if (!new Rect(host.Window.ClientSize).Contains(local) || host.Strip.ItemCount == 0)
                continue;
            var slot = TabSlot(host.Strip, local, host.Window)
                ?? new TabInsertion(host.Strip.Tabs.Last().Id, false);
            return new(null, Insertion: slot, Floating: host);
        }
        var point = workspace.PointToClient(screen);
        var target = targets.FirstOrDefault(t => t.Bounds.Contains(point)).Target;
        return target is { Row: { } row, Drop: DockDrop.Tab }
            ? target with
            {
                Insertion = TabSlot(strips[row], point, workspace),
            }
            : target;
    }

    void BeginDockDrag(string id, Control handle, PointerPressedEventArgs press)
    {
        // Capture on the source workspace or window so a tab can leave its visual tree mid-drag.
        var panel = floating.GetValueOrDefault(id);
        var grouped = panel != null && panel.Strip.ItemCount > 1;
        var moveGroup = grouped && handle is not TabItem;
        var inline = panel == null || grouped && !moveGroup;
        Control source =
            panel == null ? workspace
            : inline ? panel.Window
            : handle;
        var pointer = press.Pointer;
        var start = press.GetPosition(source);
        var grab = panel != null && !inline ? press.GetPosition(panel.Window) : press.GetPosition(handle);
        var origin = panel?.Window.Position ?? default;
        var entry = tabs[id];
        var previous = layout.Position(id, entry.Defaults.Side);
        var originalStrip = panel?.Strip ?? StripFor(id, previous);
        var previousIndex = originalStrip.Items.IndexOf(entry);
        var originalRow = layout.RowFor(id, previous);
        var savedOrder = panel?.Group.Panels.ToArray();
        var header = new Rect(
            originalStrip.TranslatePoint(default, source) ?? default,
            new Size(originalStrip.Bounds.Width, originalStrip.ItemsPanelRoot?.Bounds.Height ?? 36)
        );
        // Allow a little drift while moving along the original tab bar.
        var reorderArea = header.Inflate(6);
        TabReorderPreview? preview = null;
        Canvas? dockGuides = null;
        var startedDrag = false;
        cancelDockDrag = () => Finish(null, true);
        source.PointerMoved += MovePanel;
        source.PointerReleased += ReleasePanel;
        source.PointerCaptureLost += Lost;
        source.KeyDown += KeyPressed;
        pointer.Capture(source);

        DockTarget? ReorderTarget(Point point)
        {
            if (header.Height < 1 || !reorderArea.Contains(point))
                return null;
            var slot = TabSlot(
                originalStrip,
                new(point.X, Math.Clamp(point.Y, header.Top, header.Bottom - 1)),
                source
            );
            return slot == null || slot.Anchor == id
                ? null
                : new(previous, originalRow, Insertion: slot, Floating: panel);
        }

        PixelPoint WindowPosition(PixelPoint screen, double scaling)
        {
            var offset = PixelPoint.FromPoint(grab, scaling);
            return new(screen.X - offset.X, screen.Y - offset.Y);
        }

        void MovePanel(object? sender, PointerEventArgs e)
        {
            if (e.Pointer != pointer)
                return;
            var point = e.GetPosition(source);
            if (!startedDrag)
            {
                if (((Vector)(point - start)).Length < 5)
                    return;
                startedDrag = true;
            }

            var screen = source.PointToScreen(point);
            if (inline)
            {
                if (reorderArea.Contains(point))
                {
                    preview ??= new TabReorderPreview(originalStrip, entry);
                    preview.Move(point - start, ReorderTarget(point)?.Insertion);
                    return;
                }
                preview?.Clear();
                preview = null;
                if (panel == null)
                    Surface.Focus();
                PopOut(id, WindowPosition(screen, panel?.Window.RenderScaling ?? RenderScaling));
                inline = false;
            }
            var current = floating[id];
            current.Window.Position = WindowPosition(screen, current.Window.RenderScaling);
            if (moveGroup)
                return;
            dockGuides ??= BuildDockGuides();
            var target = FindDockTarget(screen, current, e.KeyModifiers);
            var destination = target?.Floating?.Strip
                ?? (target is { Row: { } row, Insertion: not null } ? strips[row] : null);
            if (preview?.Strip != destination)
            {
                preview?.Clear();
                preview =
                    destination == null
                        ? null
                        : new TabReorderPreview(destination, entry, target?.Floating?.Guides ?? dockGuides);
            }
            preview?.Move(default, target?.Insertion);
            PreviewDock(target == null ? null : target with { Insertion = null });
            current.Preview(target);
        }

        void ReleasePanel(object? sender, PointerReleasedEventArgs e)
        {
            if (e.Pointer != pointer || e.InitialPressMouseButton != MouseButton.Left)
                return;
            var point = e.GetPosition(source);
            var screen = source.PointToScreen(point);
            DockTarget? target = null;
            if (startedDrag && inline)
                target = ReorderTarget(point);
            else if (startedDrag && floating.TryGetValue(id, out var current))
            {
                if (!moveGroup)
                    target = FindDockTarget(screen, current, e.KeyModifiers);
                if (target == null)
                    current.Window.Position = WindowPosition(screen, current.Window.RenderScaling);
            }
            Finish(target, false);
            e.Handled = true;
        }

        void KeyPressed(object? sender, KeyEventArgs e)
        {
            if (e.Key != Avalonia.Input.Key.Escape)
                return;
            Finish(null, true);
            e.Handled = true;
        }

        void Lost(object? sender, PointerCaptureLostEventArgs e)
        {
            if (e.Pointer == pointer)
                Finish(null, true);
        }

        void Finish(DockTarget? target, bool cancel)
        {
            source.PointerMoved -= MovePanel;
            source.PointerReleased -= ReleasePanel;
            source.PointerCaptureLost -= Lost;
            source.KeyDown -= KeyPressed;
            cancelDockDrag = null;
            if (pointer.Captured == source)
                pointer.Capture(null);
            if (!startedDrag)
                return;
            preview?.Clear();
            if (dockGuides != null)
                workspace.Children.Remove(dockGuides);
            targets.Clear();

            if (inline)
            {
                if (!cancel && target?.Insertion != null)
                {
                    if (panel != null)
                        JoinFloating(id, panel, target.Insertion);
                    else
                        PlaceDock(id, previous, target);
                }
                return;
            }
            if (!floating.TryGetValue(id, out var current))
                return;
            current.Preview(null);
            if (cancel)
            {
                if (panel != null && panel != current && savedOrder != null)
                {
                    panel.Group.Panels.Clear();
                    panel.Group.Panels.AddRange(savedOrder);
                    JoinFloating(id, panel, null);
                }
                else if (panel != null)
                    current.Window.Position = origin;
                else
                {
                    layout.Floating.Remove(id);
                    CloseFloating(id);
                    var strip = StripFor(id, previous);
                    strip.Items.Insert(Math.Clamp(previousIndex, 0, strip.ItemCount), entry);
                    strip.SelectedItem = entry;
                    LayoutDock(previous);
                }
            }
            else if (target?.Floating is { } destination)
                JoinFloating(id, destination, target.Insertion);
            else if (target?.Side is { } side)
                PlaceDock(id, side, target);
            else
                SetPreference(LayoutKey, layout);
        }
    }
}
