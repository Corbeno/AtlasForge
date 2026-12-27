using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using static AtlasForge.Theme;
using static AtlasForge.Ui;

namespace AtlasForge;

/// <summary>Connects the satellite layer, credit and alignment gesture to the map.</summary>
public sealed class ImageryPlugin : IAtlasPlugin, IBackgroundLayer
{
    const KeyModifiers Align = KeyModifiers.Control;
    const string BackgroundPreference = "imagery.background";

    Editor editor = null!;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        p.Service<IBackgroundLayer>(this);
        p.EmbeddedShader(GetType().Assembly, "imagery");
        p.RenderPass("imagery", 100, () => new ImageryPass(() => imagery), "imagery");
        p.On(EditorEvent.Starting, Start);
        p.Add("imagery", UiSlot.ViewMenu, _ => ImageryControls(), 20);
        p.Add("imagery-credit", UiSlot.Attribution, _ => imageryCredit);
        p.On(EditorEvent.ViewChanged, _ => UpdateImagery());
        p.On(EditorEvent.DocumentReplaced, _ =>
        {
            offset = default;
            localImagery = false;
            dragOffset = null;
            // Opening a file disables downloads without changing the next launch's background.
            backgrounds.Changed -= SaveBackground;
            try
            {
                backgrounds.Select(BackgroundMap.MapOnly);
            }
            finally
            {
                backgrounds.Changed += SaveBackground;
            }
        });
        p.On(EditorEvent.PointerCaptureLost, _ => dragOffset = null);
        p.On(EditorEvent.Closed, _ => imagery.Dispose());
        p.Gesture("Align imagery", $"{Align} + left drag");
        p.Input(AlignImagery, priority: 100);
    }

    void AlignImagery(Editor host, RoutedEventArgs args)
    {
        if (dragOffset is { } start)
        {
            if (args is PointerReleasedEventArgs)
                dragOffset = null;
            else if (args is PointerEventArgs move && move.RoutedEvent == InputElement.PointerMovedEvent)
                SetOffset(start.Drag(host.Mouse - host.PressPosition, host.Camera));
            if (args is PointerEventArgs)
                args.Handled = true;
            return;
        }
        if (
            args is PointerPressedEventArgs e
            && imagery.Active
            && e.GetCurrentPoint(host.Surface).Properties.IsLeftButtonPressed
            && e.KeyModifiers.HasFlag(Align)
        )
        {
            e.Handled = true;
            dragOffset = offset;
            e.Pointer.Capture(host.Surface);
        }
    }

    /// <summary>Source credit shown when satellite imagery is active.</summary>
    internal readonly TextBlock imageryCredit = T(ImageryLayer.Credit, UiMetrics.CaptionFont, Muted);

    /// <summary>Shows tile loading progress or the zoom level needed for imagery.</summary>
    readonly TextBlock imageryStatus = T("", UiMetrics.CaptionFont, Mint);

    /// <summary>Displays the east and north alignment offsets in meters.</summary>
    internal readonly TextBlock offsetReadout = T("", UiMetrics.SmallFont, Mint, true);

    /// <summary>Loads satellite tiles for the renderer and reports tile progress.</summary>
    internal ImageryLayer imagery = null!;
    public bool Active => imagery?.Active == true;

    /// <summary>Background choices offered in the View menu.</summary>
    internal enum BackgroundMap
    {
        /// <summary>Show map features without satellite imagery.</summary>
        MapOnly,

        /// <summary>Show satellite imagery below features when zoomed in far enough.</summary>
        Satellite,
    }

    /// <summary>Background selector shared across openings of the View menu.</summary>
    internal ViewChoices<BackgroundMap> backgrounds = null!;

    internal static BackgroundMap SavedBackground(PluginPreferences preferences) =>
        preferences.Get(BackgroundPreference, "") == nameof(BackgroundMap.Satellite)
            ? BackgroundMap.Satellite
            : BackgroundMap.MapOnly;

    void SaveBackground(BackgroundMap choice) =>
        editor.SetPreference(BackgroundPreference, choice.ToString());

    void Start(Editor host)
    {
        editor = host;
        imagery = new(editor.Map.RequestNextFrameRendering, text => imageryStatus.Text = text);

        imageryCredit.IsVisible = false;
        backgrounds = new(
            "Imagery",
            SavedBackground(editor.Preferences),
            (BackgroundMap.MapOnly, "Map only", "OpenStreetMap features", "globe"),
            (BackgroundMap.Satellite, "Satellite", "Esri World Imagery", "layers")
        );
    }

    /// <summary>Allows imagery requests for a local map after the user selects Satellite.</summary>
    bool localImagery;

    /// <summary>True when Satellite is selected, even if the current zoom hides it.</summary>
    internal bool showImagery => backgrounds.Selected == BackgroundMap.Satellite;

    /// <summary>Alignment applied to imagery without moving map features.</summary>
    ImageryOffset offset;

    /// <summary>Alignment at the start of an imagery drag. Null when no drag is active.</summary>
    ImageryOffset? dragOffset;

    /// <summary>Builds the background choices, download notice and alignment controls.</summary>
    Control ImageryControls()
    {
        const double step = 0.25;
        Button Nudge(string arrow, string direction, double x, double y) =>
            Btn(
                arrow,
                () => SetOffset(new(offset.East + x * step, offset.North + y * step)),
                tip: $"Move imagery {direction} by {step} m"
            );
        var adjust = Col(
            4,
            Rule(),
            Columns("*,Auto", Section("Alignment"), imageryStatus),
            Columns("*,Auto", offsetReadout, Btn("Reset", () => SetOffset(default), flat: true)),
            Row(
                5,
                Nudge("←", "west", -1, 0),
                Nudge("→", "east", 1, 0),
                Nudge("↑", "north", 0, 1),
                Nudge("↓", "south", 0, -1),
                T("0.25 m", UiMetrics.CaptionFont, Muted)
            ),
            T("Ctrl + drag to align imagery", UiMetrics.SmallFont, Muted)
        );
        imageryStatus.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
        void RefreshControls()
        {
            adjust.IsVisible = showImagery;
            editor.ViewButton.Background = showImagery ? ActiveTool : Avalonia.Media.Brushes.Transparent;
        }
        RefreshControls();
        backgrounds.Changed += _ =>
        {
            localImagery = showImagery && editor.IsLocal && editor.DataSource?.Online != true;
            RefreshControls();
            SetOffset(offset);
        };
        backgrounds.Changed += SaveBackground;
        if (showImagery)
            SetOffset(offset);
        return Col(
            8,
            backgrounds,
            Note(
                $"Satellite imagery appears from zoom {Camera.EditingZoom}. It sends visible tile coordinates to Esri, even for local files."
            ),
            adjust
        );
    }

    /// <summary>Applies the new alignment, updates the distance display and requests a redraw.</summary>
    internal void SetOffset(ImageryOffset value)
    {
        offset = value;
        offsetReadout.Text = $"E {offset.East:+0.00;-0.00;0.00} m   N {offset.North:+0.00;-0.00;0.00} m";
        UpdateImagery();
        editor.Map.RequestNextFrameRendering();
    }

    /// <summary>Checks zoom and network choices before updating visible imagery and attribution.</summary>
    void UpdateImagery()
    {
        if (!editor.IsLocal)
            localImagery = false;
        var active = showImagery && !editor.Camera.Overview && editor.Camera.Zoom >= Camera.EditingZoom;
        if (!active)
            dragOffset = null;
        imageryCredit.IsVisible = active;
        imagery.Update(
            editor.Camera,
            active,
            editor.IsLocal ? localImagery : editor.DataSource?.AllowLayerDownloads == true,
            offset
        );
        if (showImagery && !active)
            imageryStatus.Text = $"Zoom to {Camera.EditingZoom}";
    }
}
