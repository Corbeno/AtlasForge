using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static AtlasForge.Theme;
using static AtlasForge.Ui;

namespace AtlasForge;

/// <summary>Connects the satellite layer, credit and alignment controls to the map.</summary>
public sealed class ImageryPlugin : IAtlasPlugin, IBackgroundLayer
{
    const string BackgroundPreference = "imagery.background";
    internal const string FavoritesPreference = "imagery.favorites";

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
        p.On(EditorEvent.DocumentReplaced, _ => SetOffset(default));
        p.On(EditorEvent.Closed, _ => imagery.Dispose());
    }

    internal readonly TextBlock imageryCredit = T(ImageryLayer.Credit, UiMetrics.CaptionFont, Muted);

    readonly TextBlock imageryStatus = T("", UiMetrics.CaptionFont, Mint);

    internal readonly TextBlock offsetReadout = T("", UiMetrics.SmallFont, Mint, true);
    readonly TextBlock distance = T("0 m", UiMetrics.CaptionFont, Muted);

    internal ImageryLayer imagery = null!;
    public bool Active => imagery?.Active == true;

    internal enum BackgroundMap
    {
        MapOnly,

        Satellite,
    }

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
        var favorites = editor.Preferences.Get(FavoritesPreference, Array.Empty<string>()).ToHashSet();
        backgrounds = new(
            "Imagery sources",
            SavedBackground(editor.Preferences),
            (BackgroundMap.MapOnly, "Map only", "OpenStreetMap", null),
            (
                BackgroundMap.Satellite,
                "Esri World Imagery",
                "Satellite",
                favorites.Contains(nameof(BackgroundMap.Satellite))
            )
        );
        backgrounds.FavoriteChanged += (id, favorite) =>
        {
            if (favorite)
                favorites.Add(id.ToString());
            else
                favorites.Remove(id.ToString());
            editor.SetPreference(FavoritesPreference, favorites);
        };
    }

    /// <summary>True when Satellite is selected, even if the current zoom hides it.</summary>
    internal bool showImagery => backgrounds.Selected == BackgroundMap.Satellite;

    // Opening another document resets imagery alignment.
    ImageryOffset offset;

    Control ImageryControls()
    {
        const double step = 0.25;
        Button Nudge(string arrow, string direction, double x, double y) =>
            Btn(
                arrow,
                () => SetOffset(new(offset.East + x * step, offset.North + y * step)),
                tip: $"Move imagery {direction} by {step} m"
            );
        var details = Col(
            4,
            Columns("*,Auto", offsetReadout, Btn("Reset", () => SetOffset(default), flat: true)),
            Row(
                5,
                Nudge("←", "west", -1, 0),
                Nudge("→", "east", 1, 0),
                Nudge("↑", "north", 0, 1),
                Nudge("↓", "south", 0, -1),
                T("0.25 m", UiMetrics.CaptionFont, Muted)
            ),
            imageryStatus
        );
        details.IsVisible = false;
        var arrow = Icon("chevron", Muted, 16);
        var toggle = Btn("", null, flat: true);
        toggle.Padding = new(9, 5);
        toggle.HorizontalAlignment = HorizontalAlignment.Stretch;
        toggle.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        toggle.Content = Columns("*,Auto", T("Align imagery"), Row(10, distance, arrow));
        toggle.Click += (_, _) =>
        {
            details.IsVisible = !details.IsVisible;
            arrow.RenderTransform = new RotateTransform(details.IsVisible ? 180 : 0);
        };
        var adjust = Col(4, Rule(), toggle, details);
        void RefreshControls()
        {
            adjust.IsVisible = showImagery;
            editor.ViewButton.Background = showImagery ? ActiveTool : Avalonia.Media.Brushes.Transparent;
        }
        RefreshControls();
        backgrounds.Changed += _ =>
        {
            RefreshControls();
            SetOffset(offset);
        };
        backgrounds.Changed += SaveBackground;
        if (showImagery)
            SetOffset(offset);
        return Col(4, backgrounds, adjust);
    }

    internal void SetOffset(ImageryOffset value)
    {
        offset = value;
        distance.Text = $"{Math.Sqrt(offset.East * offset.East + offset.North * offset.North):0.##} m";
        offsetReadout.Text = $"E {offset.East:+0.00;-0.00;0.00} m   N {offset.North:+0.00;-0.00;0.00} m";
        UpdateImagery();
        editor.Map.RequestNextFrameRendering();
    }

    void UpdateImagery()
    {
        var active = showImagery && !editor.Camera.Overview && editor.Camera.Zoom >= Camera.EditingZoom;
        imageryCredit.IsVisible = active;
        imagery.Update(editor.Camera, active, !PluginHost.Args.Contains("--offline"), offset);
        if (showImagery && !active)
            imageryStatus.Text = $"Zoom to {Camera.EditingZoom}";
    }
}
