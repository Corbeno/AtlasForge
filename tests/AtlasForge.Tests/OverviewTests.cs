namespace AtlasForge.Tests;

public class OverviewTests
{
    [Fact]
    public void NoStoreTilesSurviveOnlyWhileVisible()
    {
        var transient = new Raster(16, 10, 20);
        var ordinary = new Raster(16, 11, 20);
        Raster[] cached = [transient, ordinary];
        Assert.Empty(Overview.Evictions(cached, [transient], k => k == transient));
        Assert.Equal(transient, Assert.Single(Overview.Evictions(cached, [ordinary], k => k == transient)));
    }

    [Fact]
    public void ShrinkingViewportReclaimsEntireExcessWithoutEvictingVisibleTiles()
    {
        var cached = Enumerable
            .Range(0, RenderMetrics.TileCacheSize + 8)
            .Select(x => new Raster(16, x, 20))
            .ToArray();
        Assert.Empty(Overview.Evictions(cached, cached, _ => false));
        var drop = Overview.Evictions(cached, [cached[0]], k => k == cached[^1]).ToHashSet();
        Assert.Equal(8, drop.Count);
        Assert.Contains(cached[^1], drop);
        Assert.DoesNotContain(cached[0], drop);
    }
}
