using System.Diagnostics;

namespace AtlasForge.Tests;

public sealed class FrameTimingsTests
{
    static long Ms(long milliseconds) => milliseconds * Stopwatch.Frequency / 1000;

    [Fact]
    public void WindowCallbacksAndMapSubmissionsHaveIndependentRates()
    {
        var timings = new FrameTimings(0, 7);
        for (int i = 0; i < 30; i++)
            timings.WindowFrame();
        timings.ObserveMap(8, Ms(10));
        timings.ObserveMap(8, Ms(10));
        timings.ObserveMap(9, Ms(60));
        timings.ObserveMap(10, Ms(75));
        var sample = timings.Read(Ms(500));
        Assert.Equal(60, sample.WindowFps);
        Assert.Equal(6, sample.MapFps);
        Assert.Equal(50, sample.PeakGapMs!.Value, 2);
        Assert.Null(sample.InputMs);
    }

    [Fact]
    public void OnlyTheLatestViewChangingPointerContributesToEachDraw()
    {
        var timings = new FrameTimings(0, 0);
        timings.Pointer(Ms(5));
        timings.ViewChanged();
        timings.Pointer(Ms(15));
        timings.ViewChanged();
        timings.Pointer(Ms(19)); // Hover without a camera update.
        timings.WindowFrame();
        timings.ObserveMap(1, Ms(20));
        timings.ObserveMap(2, Ms(40));
        timings.Pointer(Ms(45));
        timings.ViewChanged();
        timings.ObserveMap(3, Ms(60));
        Assert.Equal(10, timings.Read(Ms(500)).InputMs!.Value, 2);
    }

    [Fact]
    public void AContinuousPanRetainsGapsAcrossReportsButIdleTimeDoesNotSpike()
    {
        var timings = new FrameTimings(0, 0);
        timings.ObserveMap(1, Ms(490));
        timings.Read(Ms(500));
        timings.ObserveMap(2, Ms(520));
        Assert.Equal(30, timings.Read(Ms(1000)).PeakGapMs!.Value, 2);

        timings.WindowFrame();
        var idle = timings.Read(Ms(1500));
        Assert.Equal(0, idle.MapFps);
        Assert.Null(idle.PeakGapMs);
        Assert.Null(idle.InputMs);
        timings.ObserveMap(3, Ms(1515));
        Assert.Null(timings.Read(Ms(2000)).PeakGapMs);
    }
}
