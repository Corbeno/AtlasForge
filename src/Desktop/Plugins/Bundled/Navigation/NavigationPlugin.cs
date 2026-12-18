using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using static AtlasForge.Ui;
using B = AtlasForge.Keybinds;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

/// <summary>Registers map movement commands, pointer navigation and overview controls.</summary>
internal sealed class NavigationPlugin : IAtlasPlugin
{
    Editor editor = null!;
    bool panning;
    Point downCenter;

    public void Configure(PluginBuilder p)
    {
        p.On(EditorEvent.Starting, e => editor = e);
        p.Command(B.World, _ => WorldMap());
        p.Command(B.ZoomIn, _ => Zoom(1));
        p.Command(B.ZoomOut, _ => Zoom(-1));
        p.Command(B.PanLeft, _ => Pan(-1, 0, false));
        p.Command(B.PanLeftMore, _ => Pan(-1, 0, true));
        p.Command(B.PanRight, _ => Pan(1, 0, false));
        p.Command(B.PanRightMore, _ => Pan(1, 0, true));
        p.Command(B.PanUp, _ => Pan(0, -1, false));
        p.Command(B.PanUpMore, _ => Pan(0, -1, true));
        p.Command(B.PanDown, _ => Pan(0, 1, false));
        p.Command(B.PanDownMore, _ => Pan(0, 1, true));
        p.Command(B.ZoomInMore, _ => Zoom(2));
        p.Command(B.ZoomOutMore, _ => Zoom(-2));
        p.Add("navigation", UiSlot.Map, _ => Navigation());
        p.On(EditorEvent.PointerCaptureLost, _ => panning = false);
        p.On(EditorEvent.ToolChanged, _ => panning = false);
        p.On(EditorEvent.OverviewChanged, _ => panning = false);
        p.Gesture("Pan in any tool", "Right or middle drag");
        p.Gesture("Zoom at pointer", "Scroll");
        p.Gesture("Zoom in overview", "Double-click");
        p.Gesture("Edit at pointer in overview", $"{B.JumpToEdit} + double-click");
        p.Input((_, args) => Navigate(args));
    }

    void Pan(int x, int y, bool more)
    {
        var cam = editor.Camera;
        var distance = more ? 0.5 : 0.1;
        cam.Center += new Point(x * cam.Size.Width, y * cam.Size.Height) * (distance / cam.Scale);
        editor.Hover = null;
        editor.View();
    }

    /// <summary>Builds the zoom and world buttons beside the map.</summary>
    Control Navigation()
    {
        var nav = Card(
            Col(
                2,
                editor.CommandButton("", "plus", B.ZoomIn, flat: true),
                editor.CommandButton("", "minus", B.ZoomOut, flat: true),
                Rule(),
                editor.CommandButton("", "globe", B.World, flat: true)
            ),
            Palette.Panel,
            3
        );
        nav.HorizontalAlignment = HorizontalAlignment.Right;
        nav.VerticalAlignment = VerticalAlignment.Top;
        nav.Margin = new(14, 16);

        return nav;
    }

    /// <summary>Centers the world at the widest zoom level and returns keyboard focus to the map.</summary>
    void WorldMap()
    {
        editor.IsLocal = false;
        editor.Camera.Zoom = editor.Camera.WorldZoom;
        editor.Camera.Center = new(Mercator.World / 2, Mercator.World / 2);
        editor.View();
        editor.Surface.Focus();
    }

    /// <summary>Changes zoom around the center of the map.</summary>
    /// <param name="delta">Zoom levels to add. Negative values zoom out.</param>
    internal void Zoom(double delta)
    {
        editor.Camera.ZoomAt(new Point(editor.Camera.Size.Width / 2, editor.Camera.Size.Height / 2), delta);
        editor.View();
    }

    /// <summary>Zooms at the pointer or starts a pan. A double-click in overview mode zooms toward the click.</summary>
    void Navigate(RoutedEventArgs args)
    {
        if (args is PointerWheelEventArgs wheel)
        {
            editor.Camera.ZoomAt(wheel.GetPosition(editor.Surface), wheel.Delta.Y * MapDefaults.WheelStep);
            editor.View();
            wheel.Handled = true;
        }
        if (args is PointerReleasedEventArgs)
        {
            panning = false;
            return;
        }
        if (panning && args is PointerEventArgs move && move.RoutedEvent == InputElement.PointerMovedEvent)
        {
            if (editor.HasDragged)
            {
                editor.Camera.Center = Mercator.Clamp(
                    downCenter - (editor.Mouse - editor.PressPosition) / editor.Camera.Scale
                );
                editor.Hover = null;
                editor.View();
            }
            move.Handled = true;
            return;
        }
        if (args is not PointerPressedEventArgs e)
            return;
        var pt = e.GetCurrentPoint(editor.Surface);
        e.Handled = true;
        if (editor.Camera.Overview && pt.Properties.IsLeftButtonPressed && e.ClickCount >= 2)
        {
            editor.Camera.Center = Mercator.Clamp(editor.Camera.World(editor.Mouse));
            editor.Camera.Zoom = e.KeyModifiers.HasFlag(B.JumpToEdit)
                ? MapDefaults.DetailZoom
                : Math.Min(MapDefaults.DetailZoom, editor.Camera.Zoom + 2);
            editor.View();
            return;
        }
        panning = true;
        downCenter = editor.Camera.Center;
        e.Pointer.Capture(editor.Surface);
    }
}
