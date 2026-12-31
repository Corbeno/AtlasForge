using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace AtlasForge;

partial class SmokeEditor
{
    readonly Pointer pointer = new(55, PointerType.Mouse, true);

    Point Root(Point p) => Surface.TranslatePoint(p, this)!.Value;

    void CheckDockDrag(TabControl strip)
    {
        var tab = strip.GetVisualDescendants().OfType<TabItem>().Single();
        var start = tab.TranslatePoint(new(10, 10), this)!.Value;
        var end = new Point(ClientSize.Width / 2, ClientSize.Height - 70);
        var pressed = new PointerPointProperties(
            RawInputModifiers.LeftMouseButton,
            PointerUpdateKind.LeftButtonPressed
        );
        var released = new PointerPointProperties(
            RawInputModifiers.None,
            PointerUpdateKind.LeftButtonReleased
        );
        void Drag(Point destination)
        {
            tab.RaiseEvent(
                new PointerPressedEventArgs(tab, pointer, this, start, 1, pressed, KeyModifiers.None, 1)
            );
            MoveTo(tab.TranslatePoint(new(30, 10), this)!.Value, inline: true);
            MoveTo(destination);
            Test(
                this.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Dock bottom"),
                "Show dock preview"
            );
        }

        void MoveTo(Point destination, bool inline = false)
        {
            var source = (Control)pointer.Captured!;
            source.RaiseEvent(
                new PointerEventArgs(
                    PointerMovedEvent,
                    source,
                    pointer,
                    this,
                    destination,
                    2,
                    pressed,
                    KeyModifiers.None
                )
            );
            UpdateLayout();
            if (inline)
            {
                Test(
                    !OwnedWindows.Any() && strip.SelectedItem == tab,
                    "Stay docked until leaving the tab bar"
                );
                return;
            }
            var panel = OwnedWindows.Single();
            Test(
                panel.PointToScreen(new Point(10, 10)) == this.PointToScreen(destination),
                "Torn-off window follows the same press"
            );
        }

        void ReleaseAt(Point destination)
        {
            var source = (Control)pointer.Captured!;
            source.RaiseEvent(
                new PointerReleasedEventArgs(
                    source,
                    pointer,
                    this,
                    destination,
                    3,
                    released,
                    KeyModifiers.None,
                    MouseButton.Left
                )
            );
            UpdateLayout();
        }

        var center = new Point(ClientSize.Width / 2, ClientSize.Height / 2);
        Drag(center);
        PressMapKey(Avalonia.Input.Key.Escape);
        UpdateLayout();
        Test(pointer.Captured == null && strip.IsVisible && !OwnedWindows.Any(), "Escape cancels tear-off");
        Drag(center);
        MoveTo(end);
        ReleaseAt(end);
        Test(
            !strip.IsVisible
                && IsDockActive("validation.panel")
                && DockLayout.Read(Preferences).Position("validation.panel", DockSide.Left)
                    == DockSide.Bottom,
            "Drag and remember Validation"
        );
        ResetDocks();
        UpdateLayout();
        Test(strip.IsVisible && strip.SelectedItem == tab, "Reset dock layout");
        var content = tab.Content;
        Drag(center);
        var outside = new Point(ClientSize.Width + 80, 100);
        MoveTo(outside);
        ReleaseAt(outside);
        Test(
            DockLayout.Read(Preferences).Floating.TryGetValue("validation.panel", out var saved)
                && new PixelPoint(saved.X, saved.Y) == OwnedWindows.Single().Position,
            "Remember dragged-out panel"
        );
        var detached = OwnedWindows.Single();
        detached.UpdateLayout();
        Test(!strip.IsVisible && TopLevel.GetTopLevel((Control)content!) == detached, "Detach live panel");
        var close = detached
            .GetVisualDescendants()
            .OfType<Button>()
            .Single(b => ToolTip.GetTip(b) as string == "Close Validation");
        var header = detached.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "FloatingHeader");
        var offset = close.TranslatePoint(default, header)!.Value;
        Test(
            offset.Y >= 4
                && Math.Abs(header.Bounds.Height - close.Bounds.Height - 2 * offset.Y) <= 1
                && offset.X > detached.ClientSize.Width - 44,
            $"Center the close button in the floating header ({offset}, {close.Bounds}, {header.Bounds}, {detached.ClientSize})"
        );
        using (
            var preview = new RenderTargetBitmap(
                new((int)detached.ClientSize.Width, (int)detached.ClientSize.Height)
            )
        )
        {
            preview.Render(detached);
            preview.Save("floating-panel.png");
        }
        close.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Test(!OwnedWindows.Any() && !IsDockActive("validation.panel"), "Hide floating panel");
        Run("validation.toggle");
        Test(IsDockActive("validation.panel"), "Reopen floating panel");
        OwnedWindows.Single().Close();
        UpdateLayout();
        Test(strip.IsVisible && strip.SelectedItem == tab && tab.Content == content, "Return floating panel");
        CheckFloatingDrag(tab, content);
        Program.Log("Panel drag, cancellation, reset, pop-out and drag back passed.");
    }

    void CheckFloatingDrag(TabItem tab, object? content)
    {
        tab.ContextMenu!.Items.OfType<MenuItem>()
            .Single(item => item.Header as string == "Pop out")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        UpdateLayout();
        var window = OwnedWindows.Single();
        window.Position = new PixelPoint(Position.X + 120, Position.Y + 80);
        window.UpdateLayout();
        Test(window.SystemDecorations == SystemDecorations.None, "Use the panel header only");
        var handle = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "FloatingHeader");
        var origin = window.Position;
        var start = handle.TranslatePoint(new(10, 10), window)!.Value;
        var target = this.PointToScreen(new Point(ClientSize.Width - 40, ClientSize.Height / 2));
        var pressed = new PointerPointProperties(
            RawInputModifiers.LeftMouseButton,
            PointerUpdateKind.LeftButtonPressed
        );
        var released = new PointerPointProperties(
            RawInputModifiers.None,
            PointerUpdateKind.LeftButtonReleased
        );

        void Drag(KeyModifiers mods = KeyModifiers.None)
        {
            handle.RaiseEvent(
                new PointerPressedEventArgs(handle, pointer, window, start, 1, pressed, mods, 1)
            );
            handle.RaiseEvent(
                new PointerEventArgs(
                    PointerMovedEvent,
                    handle,
                    pointer,
                    window,
                    window.PointToClient(target),
                    2,
                    pressed,
                    mods
                )
            );
            UpdateLayout();
            Test(
                window.Position != origin && window.PointToScreen(start) == target,
                "Floating header follows pointer"
            );
        }
        void Release(KeyModifiers mods = KeyModifiers.None) =>
            handle.RaiseEvent(
                new PointerReleasedEventArgs(
                    handle,
                    pointer,
                    window,
                    window.PointToClient(target),
                    3,
                    released,
                    mods,
                    MouseButton.Left
                )
            );

        Drag();
        Test(
            window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Release to dock right")
                && this.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Dock right"),
            "Preview docking from another window"
        );
        handle.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Avalonia.Input.Key.Escape });
        Test(
            pointer.Captured == null && window.IsVisible && window.Position == origin,
            "Cancel floating drag"
        );
        Drag(KeyModifiers.Control);
        Release(KeyModifiers.Control);
        Test(
            window.IsVisible && window.PointToScreen(start) == target,
            "Keep window floating over dock with Ctrl"
        );
        window.Position = origin;
        Drag();
        Release();
        UpdateLayout();
        var saved = DockLayout.Read(Preferences);
        Test(
            !OwnedWindows.Any()
                && tab.Content == content
                && IsDockActive("validation.panel")
                && !saved.Floating.ContainsKey("validation.panel")
                && saved.Position("validation.panel", DockSide.Left) == DockSide.Right,
            "Drag live panel back to the right"
        );
        ResetDocks();
        UpdateLayout();
    }

    void DragControl(Window owner, Control control, PixelPoint target, Action<Control>? onMove = null)
    {
        var pressed = new PointerPointProperties(
            RawInputModifiers.LeftMouseButton,
            PointerUpdateKind.LeftButtonPressed
        );
        var released = new PointerPointProperties(
            RawInputModifiers.None,
            PointerUpdateKind.LeftButtonReleased
        );
        var start = control.TranslatePoint(new(10, Math.Min(10, control.Bounds.Height / 2)), owner)!.Value;
        // Emulate implicit pointer capture by the platform before the routed press.
        pointer.Capture(control);
        control.RaiseEvent(
            new PointerPressedEventArgs(control, pointer, owner, start, 1, pressed, KeyModifiers.None, 1)
        );
        var source = (Control)pointer.Captured!;
        source.RaiseEvent(
            new PointerEventArgs(
                PointerMovedEvent,
                source,
                pointer,
                owner,
                owner.PointToClient(target),
                2,
                pressed,
                KeyModifiers.None
            )
        );
        UpdateLayout();
        onMove?.Invoke(source);
        source.RaiseEvent(
            new PointerReleasedEventArgs(
                source,
                pointer,
                owner,
                owner.PointToClient(target),
                3,
                released,
                KeyModifiers.None,
                MouseButton.Left
            )
        );
        pointer.Capture(null);
        UpdateLayout();
    }

    void CheckStackedDocks()
    {
        const string id = "probe.results";
        UpdateLayout();
        var window = OwnedWindows.Single();
        window.UpdateLayout();
        var handle = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "FloatingHeader");
        var top = this.GetVisualDescendants().OfType<TabControl>().Single(t => t.IsVisible);
        var grid = (Grid)top.Parent!;
        DragControl(window, handle, top.PointToScreen(new(100, top.Bounds.Height - 40)));
        Test(
            IsDockActive(id) && IsDockActive("probe.tab") && !OwnedWindows.Any(),
            "Stack below a plugin tab"
        );
        var bottom = grid.Children.OfType<TabControl>().Single(t => t != top && t.IsVisible);
        var divider = grid.Children.OfType<GridSplitter>().Single();
        Test(bottom.Bounds.Top >= top.Bounds.Bottom + 5, "Divider separates the two panels");
        var before = top.Bounds.Height;
        DragControl(this, divider, divider.PointToScreen(new(10, 45)));
        var after = top.Bounds.Height;
        Test(after > before + 20, "Drag stack divider to resize both panels");
        var saved = DockLayout.Read(Preferences).Stack(DockSide.Left);
        Test(
            saved.Count == 2 && saved[0].Weight > saved[1].Weight && saved[1].Panels.Contains(id),
            "Remember stack and divider"
        );
        SetDockVisible(id, false);
        UpdateLayout();
        Test(top.Bounds.Height > after, "Hidden group gives space back");
        SetDockVisible(id, true);
        UpdateLayout();
        Test(Math.Abs(top.Bounds.Height - after) < 2, "Reopen at saved proportions");
        var tab = (TabItem)bottom.SelectedItem!;
        DragControl(this, tab, grid.PointToScreen(new(100, 45)));
        Test(
            tab.FindAncestorOfType<TabControl>()!.Bounds.Bottom <= top.Bounds.Top,
            "Stack above a plugin tab"
        );
        DragControl(this, tab, grid.PointToScreen(new(100, grid.Bounds.Height * .6)));
        Test(
            IsDockActive(id)
                && IsDockActive("probe.tab")
                && tab.FindAncestorOfType<TabControl>()!.Bounds.Top >= top.Bounds.Bottom,
            "Lower half inserts below on the left"
        );
        var title = tab.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Results");
        var destination = (TabItem)top.Items[0]!;
        DragControl(this, title, top.PointToScreen(new(12, 18)), _ =>
            Test(
                destination.RenderTransform is TranslateTransform slide
                    && slide.GetBaseValue((AvaloniaProperty)TranslateTransform.XProperty) is double x
                    && x > 0
                    && top.ItemCount == 1,
                "Slide the destination tab aside before joining its group"
            )
        );
        Test(
            destination.RenderTransform == null
                && top.ItemCount == 2
                && top.Items[0] == tab
                && top.SelectedItem == tab
                && !grid.Children.OfType<GridSplitter>().Any(),
            "Group left tabs before the existing tab"
        );
        SetDockVisible(id, false);
        SetDockVisible(id, true);
        UpdateLayout();
        Test(top.Items[0] == tab, "Reopen at the chosen tab position");
        var other = top.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Test");
        DragControl(this, other, other.PointToScreen(new(10, Math.Min(10, other.Bounds.Height / 2))));
        Test(IsDockActive("probe.tab") && !OwnedWindows.Any(), "Click a grouped title without dragging");
        var afterTestTab = top.PointToScreen(new(160, 18));
        var neighbor = (TabItem)top.Items[1]!;
        void CheckInline(Control source)
        {
            Test(
                !OwnedWindows.Any() && top.ItemCount == 2 && top.SelectedItem == tab,
                "Keep both tabs docked while reordering"
            );
            Test(
                tab.RenderTransform is TranslateTransform { X: > 0 }
                    && neighbor.RenderTransform is TranslateTransform slide
                    && slide.GetBaseValue((AvaloniaProperty)TranslateTransform.XProperty) is double x
                    && x < 0,
                "Drag the selected tab right and slide its neighbor left before release"
            );
        }
        DragControl(this, tab, afterTestTab, source =>
        {
            CheckInline(source);
            source.RaiseEvent(
                new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Avalonia.Input.Key.Escape }
            );
        });
        Test(
            top.Items[0] == tab
                && !OwnedWindows.Any()
                && tab.RenderTransform == null
                && neighbor.RenderTransform == null,
            "Escape cancels in-place reorder and restores both headers"
        );
        DragControl(this, tab, afterTestTab, CheckInline);
        Test(
            top.Items[1] == tab
                && DockLayout
                    .Read(Preferences)
                    .RowFor(id, DockSide.Left)
                    .Panels.SequenceEqual(["probe.tab", id]),
            "Reorder within a group and save the tab order"
        );
        MoveDock("atlas.inspector", DockSide.Left);
        var inspector = (TabItem)top.SelectedItem!;
        var headers = top.ItemsPanelRoot!;
        headers.Width = 125;
        headers.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        inspector.Height = 46;
        UpdateLayout();
        Test(tab.TranslatePoint(default, top)!.Value.Y >= 36, "Wrap the second tab");
        var previewY = double.NaN;
        DragControl(this, inspector, tab.PointToScreen(new(12, 18)), _ =>
        {
            if (
                tab.RenderTransform is TranslateTransform slide
                && slide.GetBaseValue((AvaloniaProperty)TranslateTransform.YProperty) is double offset
            )
                previewY = tab.Bounds.Y + offset;
        });
        Test(top.Items[1] == inspector && top.Items[2] == tab, "Insert before a wrapped tab");
        Test(
            Math.Abs(previewY - tab.Bounds.Y) < 1,
            "Wrapped preview matches the final position with mixed header heights"
        );
        inspector.ClearValue(HeightProperty);
        headers.ClearValue(WidthProperty);
        headers.ClearValue(HorizontalAlignmentProperty);
        SetDockVisible("atlas.inspector", false);
        Program.Log("Stack, resize, restore, group, switch and reorder wrapped tabs passed.");
    }

    void Click(
        Point p,
        int clicks = 1,
        Point? drag = null,
        KeyModifiers mods = KeyModifiers.None,
        bool right = false
    )
    {
        PressAt(p, right, mods, clicks);
        if (drag is { } destination)
            DragTo(destination, right, mods);
        ReleaseAt(drag ?? p, right, mods);
    }

    void PressAt(Point p, bool right, KeyModifiers mods = KeyModifiers.None, int clicks = 1)
    {
        var pressed = new PointerPointProperties(
            right ? RawInputModifiers.RightMouseButton : RawInputModifiers.LeftMouseButton,
            right ? PointerUpdateKind.RightButtonPressed : PointerUpdateKind.LeftButtonPressed
        );
        Press(
            Surface,
            new PointerPressedEventArgs(Surface, pointer, this, Root(p), 1, pressed, mods, clicks)
        );
    }

    void DragTo(Point p, bool right, KeyModifiers mods = KeyModifiers.None)
    {
        var buttons = right ? RawInputModifiers.RightMouseButton : RawInputModifiers.LeftMouseButton;
        var move = new PointerPointProperties(buttons, PointerUpdateKind.Other);
        Move(
            Surface,
            new PointerEventArgs(PointerMovedEvent, Surface, pointer, this, Root(p), 2, move, mods)
        );
    }

    void ReleaseAt(Point p, bool right, KeyModifiers mods = KeyModifiers.None)
    {
        var released = new PointerPointProperties(
            RawInputModifiers.None,
            right ? PointerUpdateKind.RightButtonReleased : PointerUpdateKind.LeftButtonReleased
        );
        Release(
            Surface,
            new PointerReleasedEventArgs(
                Surface,
                pointer,
                this,
                Root(p),
                3,
                released,
                mods,
                right ? MouseButton.Right : MouseButton.Left
            )
        );
    }

    static void Test(bool value, string reason)
    {
        if (!value)
            throw new InvalidOperationException(reason);
    }

    void PressMapKey(Avalonia.Input.Key key) =>
        Keys(Surface, new KeyEventArgs { Key = key, Source = Surface });

    Button WithTip(string tip) =>
        this.GetVisualDescendants().OfType<Button>().Single(b => ToolTip.GetTip(b) as string == tip);

    void HoverAt(Point p) =>
        Move(
            Surface,
            new PointerEventArgs(
                PointerMovedEvent,
                Surface,
                pointer,
                this,
                Root(p),
                4,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other),
                KeyModifiers.None
            )
        );

    void CheckMenuOnly(Point position, bool area)
    {
        Click(position, right: true);
        UpdateLayout();
        Test(
            featureMenu?.IsOpen == true
                && Selected is { Type: Kind.Way } hit
                && Doc.Index.Shapes[hit].IsArea == area
                && !sidebar.IsVisible
                && !IsDockActive("atlas.inspector"),
            "Right-click highlights the menu target without opening the inspector"
        );
        featureMenu!.Close();
        Test(Selected == null && !sidebar.IsVisible, "Closing the menu leaves the inspector closed");
    }

    static Button SettingsAction(Window window, string label) =>
        window
            .GetVisualDescendants()
            .OfType<Button>()
            .Single(b =>
                b.Content is StackPanel row && row.Children.OfType<TextBlock>().Any(t => t.Text == label)
            );
}
