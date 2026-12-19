using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

/// <summary>Registers map movement commands, pointer navigation and overview controls.</summary>
public sealed class NavigationPlugin : IAtlasPlugin
{
    /// <summary>File that stores the startup location. Null disables reading and saving it.</summary>
    internal string? viewPath = PluginHost.Args.Contains("--smoke") ? null : MapView.FilePath;

    /// <summary>Latest camera position waiting to be saved. Null when no write is pending.</summary>
    MapView? pendingView;

    /// <summary>Earliest Environment.TickCount64 value at which the timer should save the pending view.</summary>
    long saveAfter;

    /// <summary>Restores the last saved view or shows the world on first launch.</summary>
    /// <param name="forceWorld">Skip the saved location and open at world scale.</param>
    internal void StartMap(bool forceWorld, bool refresh = true)
    {
        if (!forceWorld && viewPath != null && MapView.Read(viewPath) is { } saved)
        {
            editor.Camera.Center = saved.Center();
            editor.Camera.Zoom = saved.Zoom;
        }
        else
        {
            editor.Camera.Center = Mercator.Project(0, 0);
            editor.Camera.Zoom = 0;
        }
        if (refresh)
            editor.View(false);
    }

    /// <summary>Writes the pending startup location, if any.</summary>
    internal void SaveView()
    {
        if (pendingView == null || viewPath == null)
            return;
        if (!pendingView.Save(viewPath))
            PluginHost.Log("Could not save the startup location");
        pendingView = null;
    }

    readonly TextBlock zoom = T("", UiMetrics.SmallFont, Palette.Text, true);
    readonly TextBlock coords = T("", UiMetrics.SmallFont, Palette.Muted);
    Scale scale = null!;
    readonly NavigationKeys bindings = new();
    const KeyModifiers JumpToEdit = KeyModifiers.Shift;

    Editor editor = null!;
    bool panning;
    Point downCenter;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        p.On(EditorEvent.Starting, e =>
        {
            editor = e;
            scale = new(e);
        });
        p.Overlay("navigation.scale", 500, (e, dc) => scale.Draw(dc, e.Camera));
        p.Add("navigation.coordinates", UiSlot.Status, _ => coords, 40);
        p.Add("navigation.zoom", UiSlot.Status, _ => zoom, 50);
        p.Input(
            (e, args) =>
            {
                if (args is PointerEventArgs pointer && pointer.RoutedEvent == InputElement.PointerMovedEvent)
                    coords.Text = Mercator.Format(Mercator.Clamp(e.Camera.World(e.Mouse)));
            },
            1000
        );
        p.On(EditorEvent.Opening, e =>
        {
            if (e.IsLocal)
                e.Camera.Zoom = MapDefaults.DetailZoom;
            else
                StartMap(PluginHost.Args.Contains("--world"), false);
        });
        p.On(EditorEvent.ViewChanged, e =>
        {
            zoom.Text = $"Z {e.Camera.Zoom:F1}";
            coords.Text = Mercator.Format(e.Camera.Center);
        });
        p.On(EditorEvent.RememberView, e =>
        {
            if (viewPath != null && !e.IsLocal && e.Camera.Zoom > e.Camera.WorldZoom)
            {
                pendingView = MapView.From(e.Camera);
                saveAfter = Environment.TickCount64 + UiMetrics.ViewSaveDelayMs;
            }
        });
        p.On(EditorEvent.Tick, _ =>
        {
            if (pendingView != null && Environment.TickCount64 >= saveAfter)
                SaveView();
        });
        p.On(EditorEvent.Restarting, _ => SaveView());
        p.On(EditorEvent.Closed, _ => SaveView());
        p.Command(bindings.World, _ => WorldMap());
        p.Command(bindings.ZoomIn, _ => Zoom(1));
        p.Command(bindings.ZoomOut, _ => Zoom(-1));
        p.Command(bindings.PanLeft, _ => Pan(-1, 0, false));
        p.Command(bindings.PanLeftMore, _ => Pan(-1, 0, true));
        p.Command(bindings.PanRight, _ => Pan(1, 0, false));
        p.Command(bindings.PanRightMore, _ => Pan(1, 0, true));
        p.Command(bindings.PanUp, _ => Pan(0, -1, false));
        p.Command(bindings.PanUpMore, _ => Pan(0, -1, true));
        p.Command(bindings.PanDown, _ => Pan(0, 1, false));
        p.Command(bindings.PanDownMore, _ => Pan(0, 1, true));
        p.Command(bindings.ZoomInMore, _ => Zoom(2));
        p.Command(bindings.ZoomOutMore, _ => Zoom(-2));
        p.Add("navigation", UiSlot.Map, _ => Navigation());
        p.On(EditorEvent.PointerCaptureLost, _ => panning = false);
        p.On(EditorEvent.ToolChanged, _ => panning = false);
        p.On(EditorEvent.OverviewChanged, _ => panning = false);
        p.Gesture("Pan in any tool", "Right or middle drag");
        p.Gesture("Zoom at pointer", "Scroll");
        p.Gesture("Zoom in overview", "Double-click");
        p.Gesture("Edit at pointer in overview", $"{JumpToEdit} + double-click");
        // Panning handles presses only after editing tools and overlays have declined them.
        p.Input((_, args) => Navigate(args), priority: -100);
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
                editor.CommandButton("", "plus", bindings.ZoomIn, flat: true),
                editor.CommandButton("", "minus", bindings.ZoomOut, flat: true),
                Rule(),
                editor.CommandButton("", "globe", bindings.World, flat: true)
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
            editor.Camera.Zoom = e.KeyModifiers.HasFlag(JumpToEdit)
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
