using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

internal sealed class RenderingStats : Border
{
    readonly Editor editor;
    readonly TextBlock rate = T("— FPS", UiMetrics.SectionFont, Palette.Mint, true);
    readonly TextBlock interval = T("", UiMetrics.SmallFont);
    readonly TextBlock cpu = T("", UiMetrics.SmallFont);
    readonly TextBlock scene = T("", UiMetrics.SmallFont, Palette.Muted);
    readonly DispatcherTimer timer = new()
    {
        Interval = TimeSpan.FromMilliseconds(UiMetrics.StatusIntervalMs),
    };
    readonly Action sample;
    bool queued;
    long firstFrame;
    long lastFrame;
    int intervals;

    internal RenderingStats(Editor editor)
    {
        this.editor = editor;
        sample = SampleFrame;
        timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => UpdateTimer();
        Unloaded += (_, _) => timer.Stop();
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
        UpdateTimer();
    }

    void UpdateTimer()
    {
        timer.IsEnabled = IsLoaded && IsVisible;
        if (timer.IsEnabled)
            Refresh();
    }

    bool CanSample => timer.IsEnabled && IsEffectivelyVisible && editor.WindowState != WindowState.Minimized;

    // Use the same compositor queue as the GL control, even when only overlays change.
    // Keeping a callback queued measures the idle cadence without redrawing the map.
    void QueueFrame()
    {
        if (ElementComposition.GetElementVisual(this) is not { } visual)
            return;
        queued = true;
        visual.Compositor.RequestCompositionUpdate(sample);
    }

    void SampleFrame()
    {
        queued = false;
        // A callback queued just before disabling the meter cannot be cancelled.
        if (!CanSample)
            return;
        lastFrame = Stopwatch.GetTimestamp();
        if (firstFrame == 0)
            firstFrame = lastFrame;
        else
            intervals++;
        QueueFrame();
    }

    void Refresh()
    {
        if (!CanSample)
            return;
        if (!queued)
        {
            firstFrame = 0;
            intervals = 0;
            QueueFrame();
        }
        var map = editor.Map;

        // Leave room for the centered editing toolbar when docks narrow the map.
        Margin = new(14, editor.MapViewport.Width < 900 ? 78 : 16, 0, 0);
        if (intervals > 0 && lastFrame > firstFrame)
        {
            var elapsed = Stopwatch.GetElapsedTime(firstFrame, lastFrame);
            rate.Text = $"{intervals / elapsed.TotalSeconds:F0} FPS";
            interval.Text = $"{elapsed.TotalMilliseconds / intervals:F1} ms";
            firstFrame = lastFrame;
            intervals = 0;
        }
        cpu.Text = map.FrameCount == 0 ? "—" : $"{map.CpuMs:F2} ms";
        scene.Text = $"{map.Draws:N0} draws  ·  {map.Visible:N0} chunks";
    }
}
