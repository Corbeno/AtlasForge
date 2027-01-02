using System.Diagnostics;

namespace AtlasForge;

// All timestamps use the same Stopwatch clock as MapRenderer.FrameStart.
internal sealed class FrameTimings(long start, long frameCount)
{
    long firstCount = frameCount;
    long previousCount = frameCount;
    long previousStart;
    long pointer;
    long input;
    int callbacks;
    int delays;
    double totalDelay;
    double peakGap;

    internal readonly record struct Sample(
        double WindowFps,
        double MapFps,
        double? PeakGapMs,
        double? InputMs
    );

    internal void Pointer(long timestamp) => pointer = timestamp;

    // Only a pointer event followed by a view update can contribute latency.
    internal void ViewChanged()
    {
        input = pointer;
        pointer = 0;
    }

    internal void WindowFrame()
    {
        callbacks++;
        pointer = 0;
    }

    internal void ObserveMap(long count, long frameStart)
    {
        if (count == previousCount)
            return;
        if (previousStart != 0 && count == previousCount + 1)
            peakGap = Math.Max(
                peakGap,
                Stopwatch.GetElapsedTime(previousStart, frameStart).TotalMilliseconds
            );
        previousStart = frameStart;
        previousCount = count;
        if (input != 0 && frameStart >= input)
        {
            totalDelay += Stopwatch.GetElapsedTime(input, frameStart).TotalMilliseconds;
            delays++;
            input = 0;
        }
    }

    internal Sample Read(long now)
    {
        var seconds = Stopwatch.GetElapsedTime(start, now).TotalSeconds;
        var frames = previousCount - firstCount;
        var sample = new Sample(
            callbacks / seconds,
            frames / seconds,
            peakGap > 0 ? peakGap : null,
            delays > 0 ? totalDelay / delays : null
        );
        // Don't count the time the renderer sat idle as a slow frame on resume.
        if (frames == 0)
            previousStart = 0;
        start = now;
        firstCount = previousCount;
        callbacks = 0;
        peakGap = 0;
        delays = 0;
        totalDelay = 0;
        return sample;
    }
}
