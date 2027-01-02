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
    internal string? viewPath = MapView.FilePath;

    // Local files and world views leave the saved startup location unchanged.
    MapView? pendingView;

    long saveAfter;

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
                if (
                    !panning
                    && args is PointerEventArgs pointer
                    && pointer.RoutedEvent == InputElement.PointerMovedEvent
                )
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
        p.On(EditorEvent.Closed, _ =>
        {
            scale?.Dispose();
            SaveView();
        });
        p.Command(bindings.World, _ => WorldMap());
        p.Command(bindings.ZoomIn, _ => Zoom(1));
        p.Command(bindings.ZoomOut, _ => Zoom(-1));
        p.Command(bindings.ZoomInMore, _ => Zoom(2));
        p.Command(bindings.ZoomOutMore, _ => Zoom(-2));
        p.Add("navigation", UiSlot.Map, _ => Navigation());
        p.Add("navigation.open-in", UiSlot.HeaderLeft, WebMap.Menu, 24);
        WebMap.RegisterFeatureLink(p);
        p.On(EditorEvent.PointerCaptureLost, _ => panning = false);
        p.On(EditorEvent.ToolChanged, _ => panning = false);
        p.On(EditorEvent.OverviewChanged, _ => panning = false);
        p.On(EditorEvent.DocumentReplaced, _ => panning = false);
        p.Gesture("Pan in any tool", "Right or middle drag");
        p.Gesture("Zoom at pointer", "Scroll");
        p.Gesture("Zoom in overview", "Double-click");
        p.Gesture("Edit at pointer in overview", $"{JumpToEdit} + double-click");
        // Panning handles presses only after editing tools and overlays have declined them.
        p.Input((_, args) => Navigate(args), priority: -100);
    }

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

    void WorldMap()
    {
        panning = false;
        editor.IsLocal = false;
        editor.Camera.Zoom = editor.Camera.WorldZoom;
        editor.Camera.Center = new(Mercator.World / 2, Mercator.World / 2);
        editor.View();
        editor.Surface.Focus();
    }

    internal void Zoom(double delta) =>
        ZoomAt(new Point(editor.Camera.Size.Width / 2, editor.Camera.Size.Height / 2), delta);

    void ZoomAt(Point position, double delta)
    {
        editor.Camera.ZoomAt(position, delta);
        if (panning)
            downCenter = editor.Camera.Center + (editor.Mouse - editor.PressPosition) / editor.Camera.Scale;
        editor.View();
    }

    void PanTo(Point position)
    {
        var center = Mercator.Clamp(downCenter - (position - editor.PressPosition) / editor.Camera.Scale);
        if (center == editor.Camera.Center && editor.Hover == null)
            return;
        editor.Camera.Center = center;
        editor.Hover = null;
        editor.View();
    }

    void Navigate(RoutedEventArgs args)
    {
        if (args is PointerWheelEventArgs wheel)
        {
            ZoomAt(wheel.GetPosition(editor.Surface), wheel.Delta.Y * MapDefaults.WheelStep);
            wheel.Handled = true;
            return;
        }
        if (args is PointerReleasedEventArgs release)
        {
            if (panning && editor.HasDragged)
                PanTo(release.GetPosition(editor.Surface));
            panning = false;
            return;
        }
        if (panning && args is PointerEventArgs move && move.RoutedEvent == InputElement.PointerMovedEvent)
        {
            if (editor.HasDragged)
                PanTo(editor.Mouse);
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
