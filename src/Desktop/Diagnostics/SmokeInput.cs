using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace AtlasForge;

partial class SmokeEditor
{
    readonly Pointer pointer = new(55, PointerType.Mouse, true);

    Point Root(Point p) => Surface.TranslatePoint(p, this)!.Value;

    void Click(
        Point p,
        int clicks = 1,
        Point? drag = null,
        KeyModifiers mods = KeyModifiers.None,
        bool right = false
    )
    {
        var pressed = new PointerPointProperties(
            right ? RawInputModifiers.RightMouseButton : RawInputModifiers.LeftMouseButton,
            right ? PointerUpdateKind.RightButtonPressed : PointerUpdateKind.LeftButtonPressed
        );
        var released = new PointerPointProperties(
            RawInputModifiers.None,
            right ? PointerUpdateKind.RightButtonReleased : PointerUpdateKind.LeftButtonReleased
        );
        Press(
            Surface,
            new PointerPressedEventArgs(Surface, pointer, this, Root(p), 1, pressed, mods, clicks)
        );
        if (drag != null)
            Move(
                Surface,
                new PointerEventArgs(
                    PointerMovedEvent,
                    Surface,
                    pointer,
                    this,
                    Root(drag.Value),
                    2,
                    pressed,
                    mods
                )
            );
        Release(
            Surface,
            new PointerReleasedEventArgs(
                Surface,
                pointer,
                this,
                Root(drag ?? p),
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
                && !splitter.IsVisible,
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
