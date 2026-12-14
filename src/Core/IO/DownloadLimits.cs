namespace AtlasForge.Core;

public static class DownloadLimits
{
    public const int ParallelRequests = 2;
    public const int TimeoutSeconds = 35;
    public const int MaxResponseBytes = 64_000_000;
    public const int ScheduleDelayMs = 75;
    public const int MaxSubdivisionDepth = 2;
}
