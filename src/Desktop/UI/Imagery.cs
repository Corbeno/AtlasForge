using Avalonia;
using Avalonia.Controls;
using static AtlasForge.Theme;
using static AtlasForge.Ui;

namespace AtlasForge;

partial class Editor
{
    readonly TextBlock imageryCredit = T(ImageryLayer.Credit, UiMetrics.CaptionFont, Muted);
    readonly TextBlock imageryStatus = T("", UiMetrics.CaptionFont, Mint);
    readonly TextBlock offsetReadout = T("", UiMetrics.SmallFont, Mint, true);
    readonly ImageryLayer imagery;

    enum BackgroundMap
    {
        MapOnly,
        Satellite,
    }

    readonly ViewChoices<BackgroundMap> backgrounds = new(
        "Imagery",
        BackgroundMap.MapOnly,
        (BackgroundMap.MapOnly, "Map only", "OpenStreetMap features", "globe"),
        (BackgroundMap.Satellite, "Satellite", "Esri World Imagery", "layers")
    );
    bool localImagery;
    bool showImagery => backgrounds.Selected == BackgroundMap.Satellite;
    ImageryOffset offset;
    ImageryOffset? dragOffset;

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
        adjust.IsVisible = false;
        imageryCredit.IsVisible = false;
        imageryStatus.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
        backgrounds.Changed += _ =>
        {
            localImagery = showImagery && local && !loader.Live;
            adjust.IsVisible = showImagery;
            viewButton.Background = showImagery ? ActiveTool : Avalonia.Media.Brushes.Transparent;
            SetOffset(offset);
        };
        return Col(
            8,
            backgrounds,
            Note(
                $"Satellite imagery appears from zoom {Camera.EditingZoom}. It sends visible tile coordinates to Esri, even for local files."
            ),
            adjust
        );
    }

    void SetOffset(ImageryOffset value)
    {
        offset = value;
        offsetReadout.Text = $"E {offset.East:+0.00;-0.00;0.00} m   N {offset.North:+0.00;-0.00;0.00} m";
        UpdateImagery();
        Map.RequestNextFrameRendering();
    }

    void UpdateImagery()
    {
        var active = showImagery && !Cam.Overview && Cam.Zoom >= Camera.EditingZoom;
        if (!active)
            dragOffset = null;
        imageryCredit.IsVisible = active;
        imagery.Update(Cam, active, loader.Live || localImagery && local, offset);
        if (showImagery && !active)
            imageryStatus.Text = $"Zoom to {Camera.EditingZoom}";
    }
}
