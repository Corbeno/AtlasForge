using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace AtlasForge;

internal sealed partial class DockController
{
    DragSession? drag;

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

    DockGuides BuildDockGuides()
    {
        // Measure the remaining groups after removing the dragged tab.
        workspace.UpdateLayout();
        var guides = new DockGuides { IsHitTestVisible = false, ZIndex = 10 };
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
                guides.AddTarget(area, new(side));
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
                guides.AddTarget(new(bounds.X, bounds.Top, bounds.Width, header), new(side, row));
                if (side == DockSide.Bottom)
                {
                    guides.AddTarget(new(bounds.X, body, bounds.Width, bounds.Bottom - body), new(side));
                    continue;
                }
                var middle = body + (bounds.Height - header) / 2;
                var bottom = i + 1 == rows.Length ? area.Bottom : strips[rows[i + 1]].Bounds.Top;
                guides.AddTarget(
                    new(area.X, body, area.Width, middle - body),
                    new(side, row, DockDrop.Above)
                );
                guides.AddTarget(
                    new(area.X, middle, area.Width, bottom - middle),
                    new(side, row, DockDrop.Below)
                );
            }
        }

        return guides;
    }

    sealed class DockGuides : Canvas
    {
        readonly List<(Rect Bounds, DockTarget Target, Border Guide)> targets = [];

        public void AddTarget(Rect bounds, DockTarget target)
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
            Children.Add(guide);
            if (target is { Row: not null, Drop: DockDrop.Tab })
                targets.Insert(0, (bounds, target, guide));
            else
                targets.Add((bounds, target, guide));
        }

        public DockTarget? At(Point point) => targets.FirstOrDefault(t => t.Bounds.Contains(point)).Target;

        public void Preview(DockTarget? selected)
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
            InputElement.PointerPressedEvent,
            (_, e) =>
            {
                if (
                    drag != null
                    || e.GetCurrentPoint(handle).Properties.PointerUpdateKind
                        != PointerUpdateKind.LeftButtonPressed
                )
                    return;
                if (handle is TabItem tab)
                    tab.IsSelected = true;
                handle.Focus();
                drag = new DragSession(this, tabs[host?.Group.Active ?? id], handle, e);
                drag.Capture();
                e.Handled = true;
            },
            RoutingStrategies.Tunnel
        );
    }

    DockTarget? FindDockTarget(
        DockGuides guides,
        PixelPoint screen,
        FloatingHost dragged,
        KeyModifiers modifiers
    )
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
        var target = guides.At(point);
        return target is { Row: { } row, Drop: DockDrop.Tab }
            ? target with
            {
                Insertion = TabSlot(strips[row], point, workspace),
            }
            : target;
    }

    internal bool CancelDrag()
    {
        if (drag == null)
            return false;
        drag.Cancel();
        return true;
    }

    // All state that lives between a pointer press and its release belongs to one gesture.
    sealed class DragSession
    {
        enum Mode
        {
            Reorder,
            MovePanel,
            MoveGroup,
        }

        readonly DockController owner;
        readonly DockTab tab;
        readonly FloatingHost? originalWindow;
        readonly DockSide originalSide;
        readonly DockStrip originalStrip;
        readonly int originalIndex;
        readonly string[]? originalOrder;
        readonly PixelPoint originalPosition;
        readonly Rect header;
        readonly Control source;
        readonly IPointer pointer;
        readonly Point start;
        readonly Point grab;
        Mode mode;
        bool moving;
        TabReorderPreview? preview;
        DockGuides? guides;

        public DragSession(DockController owner, DockTab tab, Control handle, PointerPressedEventArgs press)
        {
            this.owner = owner;
            this.tab = tab;
            originalWindow = owner.floating.GetValueOrDefault(tab.Id);
            originalSide = owner.layout.Position(tab.Id, tab.Defaults.Side);
            originalStrip = originalWindow?.Strip ?? owner.StripFor(tab.Id, originalSide);
            originalIndex = originalStrip.Items.IndexOf(tab);
            originalPosition = originalWindow?.Window.Position ?? default;
            mode =
                originalWindow == null ? Mode.Reorder
                : originalStrip.ItemCount == 1 ? Mode.MovePanel
                : handle is DockTab ? Mode.Reorder
                : Mode.MoveGroup;
            // A torn-off tab leaves its original visual tree. Keep capture on a stable ancestor.
            source =
                originalWindow == null ? owner.workspace
                : mode == Mode.Reorder ? originalWindow.Window
                : handle;
            pointer = press.Pointer;
            start = press.GetPosition(source);
            grab = press.GetPosition(mode == Mode.Reorder ? handle : originalWindow!.Window);
            if (mode == Mode.Reorder)
            {
                originalOrder = originalWindow?.Group.Panels.ToArray();
                header = new Rect(
                    originalStrip.TranslatePoint(default, source) ?? default,
                    new Size(originalStrip.Bounds.Width, originalStrip.ItemsPanelRoot?.Bounds.Height ?? 36)
                );
            }
        }

        public void Capture()
        {
            source.PointerMoved += Move;
            source.PointerReleased += Release;
            source.PointerCaptureLost += Lost;
            source.KeyDown += KeyPressed;
            pointer.Capture(source);
        }

        void End()
        {
            source.PointerMoved -= Move;
            source.PointerReleased -= Release;
            source.PointerCaptureLost -= Lost;
            source.KeyDown -= KeyPressed;
            owner.drag = null;
            if (pointer.Captured == source)
                pointer.Capture(null);
            preview?.Clear();
            if (guides != null)
                owner.workspace.Children.Remove(guides);

            if (mode == Mode.MovePanel)
                owner.floating.GetValueOrDefault(tab.Id)?.Preview(null);
        }

        TabInsertion? ReorderSlot(Point point)
        {
            if (header.Height < 1 || !header.Inflate(6).Contains(point))
                return null;
            var slot = TabSlot(
                originalStrip,
                new(point.X, Math.Clamp(point.Y, header.Top, header.Bottom - 1)),
                source
            );
            return slot?.Anchor == tab.Id ? null : slot;
        }

        PixelPoint WindowPosition(PixelPoint screen, double scaling)
        {
            var offset = PixelPoint.FromPoint(grab, scaling);
            return new(screen.X - offset.X, screen.Y - offset.Y);
        }

        void Move(object? sender, PointerEventArgs e)
        {
            if (e.Pointer != pointer)
                return;
            var point = e.GetPosition(source);
            var delta = point - start;
            if (!moving && ((Vector)delta).Length < 5)
                return;
            moving = true;
            if (mode == Mode.Reorder && header.Inflate(6).Contains(point))
            {
                preview ??= new TabReorderPreview(originalStrip, tab);
                preview.Move(delta, ReorderSlot(point));
                return;
            }

            var screen = source.PointToScreen(point);
            if (mode == Mode.Reorder)
                TearOff(screen);
            if (!owner.floating.TryGetValue(tab.Id, out var current))
                return;
            current.Window.Position = WindowPosition(screen, current.Window.RenderScaling);
            if (mode == Mode.MovePanel)
                PreviewDrop(current, screen, e.KeyModifiers);
        }

        void TearOff(PixelPoint screen)
        {
            preview?.Clear();
            preview = null;
            if (originalWindow == null)
                owner.editor.Surface.Focus();
            var scale = originalWindow?.Window.RenderScaling ?? owner.editor.RenderScaling;
            owner.PopOut(tab.Id, WindowPosition(screen, scale));
            mode = Mode.MovePanel;
        }

        void PreviewDrop(FloatingHost current, PixelPoint screen, KeyModifiers modifiers)
        {
            guides ??= owner.BuildDockGuides();
            var target = owner.FindDockTarget(guides, screen, current, modifiers);
            var destination = target?.Floating?.Strip
                ?? (target is { Row: { } row, Insertion: not null } ? owner.strips[row] : null);
            if (preview?.Strip != destination)
            {
                preview?.Clear();
                preview =
                    destination == null
                        ? null
                        : new TabReorderPreview(destination, tab, target?.Floating?.Guides ?? guides);
            }
            preview?.Move(default, target?.Insertion);
            guides.Preview(target == null ? null : target with { Insertion = null });
            current.Preview(target);
        }

        void Release(object? sender, PointerReleasedEventArgs e)
        {
            if (e.Pointer != pointer || e.InitialPressMouseButton != MouseButton.Left)
                return;
            e.Handled = true;
            var point = e.GetPosition(source);
            var screen = source.PointToScreen(point);
            var target =
                guides != null && owner.floating.TryGetValue(tab.Id, out var host)
                    ? owner.FindDockTarget(guides, screen, host, e.KeyModifiers)
                    : null;
            End();
            if (!moving)
                return;
            if (mode == Mode.Reorder)
                Reorder(point);
            else
                Drop(target, screen);
        }

        void Reorder(Point point)
        {
            if (ReorderSlot(point) is not { } slot)
                return;
            if (originalWindow != null)
                owner.JoinFloating(tab.Id, originalWindow, slot);
            else
            {
                var row = owner.layout.RowFor(tab.Id, originalSide);
                owner.PlaceDock(tab.Id, originalSide, new(originalSide, row, Insertion: slot));
            }
        }

        void Drop(DockTarget? target, PixelPoint screen)
        {
            if (target?.Floating is { } destination)
                owner.JoinFloating(tab.Id, destination, target.Insertion);
            else if (target?.Side is { } side)
                owner.PlaceDock(tab.Id, side, target);
            else if (owner.floating.TryGetValue(tab.Id, out var current))
            {
                current.Window.Position = WindowPosition(screen, current.Window.RenderScaling);
                owner.SaveLayout();
            }
        }

        void KeyPressed(object? sender, KeyEventArgs e)
        {
            if (e.Key != Avalonia.Input.Key.Escape)
                return;
            Cancel();
            e.Handled = true;
        }

        void Lost(object? sender, PointerCaptureLostEventArgs e)
        {
            if (e.Pointer == pointer)
                Cancel();
        }

        public void Cancel()
        {
            End();
            if (!moving || mode == Mode.Reorder || !owner.floating.TryGetValue(tab.Id, out var current))
                return;
            if (originalWindow == current)
                current.Window.Position = originalPosition;
            else if (originalWindow != null && originalOrder != null)
            {
                originalWindow.Group.Panels.Clear();
                originalWindow.Group.Panels.AddRange(originalOrder);
                owner.JoinFloating(tab.Id, originalWindow, null);
            }
            else
            {
                owner.layout.Floating.Remove(tab.Id);
                owner.CloseFloating(tab.Id);
                originalStrip.Items.Insert(Math.Clamp(originalIndex, 0, originalStrip.ItemCount), tab);
                originalStrip.SelectedItem = tab;
                owner.LayoutDock(originalSide);
            }
        }
    }
}
