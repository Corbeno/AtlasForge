using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using static AtlasForge.Ui;
using Palette = AtlasForge.Theme;

namespace AtlasForge;

internal sealed class RenderingStats : Border
{
    readonly Editor editor;
    readonly TextBlock mapRate = T("— FPS", UiMetrics.SmallFont, Palette.Mint, true);
    readonly TextBlock mapInterval = T("—", UiMetrics.SmallFont);
    readonly TextBlock windowRate = T("— FPS", UiMetrics.SmallFont);
    readonly TextBlock windowInterval = T("—", UiMetrics.SmallFont);
    readonly TextBlock peak = T("—", UiMetrics.SmallFont);
    readonly TextBlock latency = T("—", UiMetrics.SmallFont);
    readonly TextBlock cpu = T("", UiMetrics.SmallFont);
    readonly TextBlock scene = T("", UiMetrics.SmallFont, Palette.Muted);
    readonly DispatcherTimer timer = new()
    {
        Interval = TimeSpan.FromMilliseconds(UiMetrics.StatusIntervalMs),
    };
    readonly Action sample;
    bool queued;
    FrameTimings? timings;

    internal RenderingStats(Editor editor)
    {
        this.editor = editor;
        sample = SampleFrame;
        timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => UpdateTimer();
        Unloaded += (_, _) => UpdateTimer();
        IsHitTestVisible = false;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Background = Palette.Panel;
        CornerRadius = new(UiMetrics.CardRadius);
        Padding = new(10, 7);
        Width = 208;
        mapRate.HorizontalAlignment = windowRate.HorizontalAlignment = HorizontalAlignment.Right;
        mapInterval.HorizontalAlignment = windowInterval.HorizontalAlignment = HorizontalAlignment.Right;
        static TextBlock Label(string text) => T(text, UiMetrics.SmallFont, Palette.Muted);
        Child = Col(
            3,
            Columns("*,58,66", Label("Map"), mapRate, mapInterval),
            Columns("*,58,66", Label("Window"), windowRate, windowInterval),
            Columns("*,Auto", Label("Peak map gap"), peak),
            Columns("*,Auto", Label("Input → draw"), latency),
            Columns("*,Auto", Label("Map CPU"), cpu),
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
        else
            timings = null;
    }

    bool CanSample => timer.IsEnabled && IsEffectivelyVisible && editor.WindowState != WindowState.Minimized;

    internal void Input(RoutedEventArgs args)
    {
        if (timings == null)
            return;
        // The previous GL callback may have run just after our compositor callback.
        // Account for it before a newer pointer sample can replace its timestamp.
        ObserveMap();
        timings.Pointer(args is PointerEventArgs ? Stopwatch.GetTimestamp() : 0);
    }

    internal void ViewChanged() => timings?.ViewChanged();

    void ObserveMap() => timings?.ObserveMap(editor.Map.FrameCount, editor.Map.FrameStart);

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
        ObserveMap();
        timings?.WindowFrame();
        QueueFrame();
    }

    void Refresh()
    {
        if (!CanSample)
        {
            timings = null;
            return;
        }
        var map = editor.Map;
        if (!queued)
            QueueFrame();

        // Leave room for the centered editing toolbar when docks narrow the map.
        Margin = new(14, editor.MapViewport.Width < 900 ? 78 : 16, 0, 0);
        if (timings == null)
            timings = new(Stopwatch.GetTimestamp(), map.FrameCount);
        else
        {
            ObserveMap();
            var sample = timings.Read(Stopwatch.GetTimestamp());
            mapRate.Text = $"{sample.MapFps:F0} FPS";
            windowRate.Text = $"{sample.WindowFps:F0} FPS";
            mapInterval.Text = Interval(sample.MapFps);
            windowInterval.Text = Interval(sample.WindowFps);
            peak.Text = Milliseconds(sample.PeakGapMs);
            latency.Text = Milliseconds(sample.InputMs);
        }
        cpu.Text = map.FrameCount == 0 ? "—" : $"{map.CpuMs:F2} ms";
        scene.Text = $"{map.Draws:N0} draws  ·  {map.Visible:N0} chunks";
    }

    static string Interval(double fps) => Milliseconds(fps > 0 ? 1000 / fps : null);

    static string Milliseconds(double? ms) => ms.HasValue ? $"{ms:F1} ms" : "—";
}
