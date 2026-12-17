using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using static AtlasForge.Theme;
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
    internal Border? overviewBar;
    Button backToEdit = null!;

    public void Configure(PluginBuilder p)
    {
        p.On(EditorEvent.Starting, e => editor = e);
        p.Command(B.World, _ => WorldMap());
        p.Command(B.Fit, _ => Fit());
        p.Command(B.ZoomIn, _ => Zoom(1));
        p.Command(B.ZoomOut, _ => Zoom(-1));
        p.Command(B.Return, _ => ReturnToEdit());
        p.Command(B.EditCenter, _ => EditCenter());
        p.Add("navigation", UiSlot.Map, _ => Navigation());
        p.Add("overview", UiSlot.Map, _ => OverviewTools());
        p.On(EditorEvent.PointerCaptureLost, _ => panning = false);
        p.On(EditorEvent.ToolChanged, _ => panning = false);
        p.On(EditorEvent.OverviewChanged, _ => panning = false);
        p.On(EditorEvent.ViewChanged, e =>
        {
            if (overviewBar == null)
                return;
            overviewBar.IsVisible = e.Camera.Overview;
            backToEdit.IsVisible = e.PreviousView.HasValue;
        });
        p.Gesture("Pan in any tool", "Right or middle drag");
        p.Gesture("Zoom at pointer", "Scroll");
        p.Gesture("Zoom in overview", "Double-click");
        p.Gesture("Edit at pointer in overview", $"{B.JumpToEdit} + double-click");
        p.Input((_, args) => Navigate(args));
    }

    /// <summary>Builds the zoom, world and fit buttons beside the map.</summary>
    Control Navigation()
    {
        var nav = Card(
            Col(
                2,
                editor.CommandButton("", "plus", B.ZoomIn, flat: true),
                editor.CommandButton("", "minus", B.ZoomOut, flat: true),
                Rule(),
                editor.CommandButton("", "globe", B.World, flat: true),
                editor.CommandButton("", "fit", B.Fit, flat: true)
            ),
            Palette.Panel,
            3
        );
        nav.HorizontalAlignment = HorizontalAlignment.Right;
        nav.VerticalAlignment = VerticalAlignment.Top;
        nav.Margin = new(14, 16);

        return nav;
    }

    /// <summary>Builds the controls to edit at the center or return to a previous view.</summary>
    Control OverviewTools()
    {
        backToEdit = editor.CommandButton("Return to last view", "undo", B.Return, flat: true);
        overviewBar = Card(
            Row(
                10,
                Icon("globe", Mint),
                T("Overview", UiMetrics.BodyFont, Palette.Text, true),
                editor.CommandButton("Edit at center", "select", B.EditCenter, true),
                backToEdit
            ),
            Palette.Panel,
            6
        );
        overviewBar.IsVisible = false;
        overviewBar.HorizontalAlignment = HorizontalAlignment.Center;
        overviewBar.VerticalAlignment = VerticalAlignment.Top;
        overviewBar.Margin = new(0, 16);

        return overviewBar;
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

    /// <summary>Restores the previous center and zoom if a return location exists.</summary>
    void ReturnToEdit()
    {
        if (editor.PreviousView is not { } saved)
            return;
        editor.Camera.Center = saved.Center;
        editor.Camera.Zoom = saved.Zoom;
        editor.View();
        editor.Surface.Focus();
    }

    /// <summary>Zooms to editing detail while keeping the current map center.</summary>
    void EditCenter()
    {
        editor.Camera.Zoom = MapDefaults.DetailZoom;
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

    /// <summary>Centers the loaded nodes and chooses a zoom level that leaves room around them.</summary>
    void Fit()
    {
        if (editor.Doc.Index.Shapes.Count == 0)
        {
            editor.Status("No data to fit");
            return;
        }
        var extent = Shape.Extent(
            editor.Doc.Items.Values.Where(f => f.Key.Type == Kind.Node).Select(f => f.Position)
        );
        editor.Camera.Center = extent.Center;
        editor.IsLocal = !editor.Downloads.Live;
        editor.Camera.Zoom = Math.Clamp(
            MapDefaults.ReferenceZoom
                + Math.Log2(
                    MapDefaults.FitPaddingFactor
                        * Math.Min(
                            editor.Camera.Size.Width / Math.Max(0.01, extent.Width),
                            editor.Camera.Size.Height / Math.Max(0.01, extent.Height)
                        )
                ),
            editor.Camera.WorldZoom,
            MapDefaults.MaxFitZoom
        );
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
