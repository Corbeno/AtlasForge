using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Layout;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

// Sample the map on the existing status tick. Updating this control never requests a map frame.
internal sealed class RenderingStats : Border
{
    readonly Editor editor;
    readonly TextBlock rate = T("Idle", UiMetrics.SectionFont, Palette.Mint, true);
    readonly TextBlock interval = T("", UiMetrics.SmallFont);
    readonly TextBlock cpu = T("", UiMetrics.SmallFont);
    readonly TextBlock scene = T("", UiMetrics.SmallFont, Palette.Muted);
    long lastCount;
    long lastSample;

    internal RenderingStats(Editor editor)
    {
        this.editor = editor;
        IsHitTestVisible = false;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Background = Palette.Panel;
        CornerRadius = new(UiMetrics.CardRadius);
        Padding = new(10, 7);
        Width = 184;
        interval.HorizontalAlignment = cpu.HorizontalAlignment = HorizontalAlignment.Right;
        Child = Col(
            3,
            Columns("*,Auto", rate, interval),
            Columns("*,Auto", T("Map CPU", UiMetrics.SmallFont, Palette.Muted), cpu),
            scene
        );
    }

    internal void SetEnabled(bool enabled)
    {
        IsVisible = enabled;
        if (!enabled)
            return;
        lastCount = editor.Map.FrameCount;
        lastSample = Stopwatch.GetTimestamp();
        Refresh();
    }

    internal void Refresh()
    {
        if (!IsVisible)
            return;
        var map = editor.Map;
        long now = Stopwatch.GetTimestamp();
        long count = map.FrameCount;
        long frames = count - lastCount;
        var elapsed = Stopwatch.GetElapsedTime(lastSample, now);
        lastCount = count;
        lastSample = now;

        // Leave room for the centered editing toolbar when docks narrow the map.
        Margin = new(14, editor.MapViewport.Width < 900 ? 78 : 16, 0, 0);
        if (frames > 0 && elapsed > TimeSpan.Zero)
        {
            rate.Text = $"{frames / elapsed.TotalSeconds:F0} FPS";
            interval.Text = $"{elapsed.TotalMilliseconds / frames:F1} ms";
        }
        else
        {
            rate.Text = "Idle";
            interval.Text = "";
        }
        cpu.Text = count == 0 ? "—" : $"{map.CpuMs:F2} ms";
        scene.Text = $"{map.Draws:N0} draws  ·  {map.Visible:N0} chunks";
    }
}
