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
    CheckBox satellite = null!;
    bool localImagery;
    bool showImagery => satellite.IsChecked == true;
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
        imageryStatus.IsVisible = false;
        imageryStatus.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
        satellite = Check("Satellite", false, value =>
        {
            localImagery = value && local && !loader.Live;
            adjust.IsVisible = value;
            imageryStatus.IsVisible = value;
            SetOffset(offset);
        });
        ToolTip.SetTip(satellite, "Show Esri World Imagery beneath OSM data for tracing");
        return Col(2, Columns("Auto,*", satellite, imageryStatus), adjust);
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
