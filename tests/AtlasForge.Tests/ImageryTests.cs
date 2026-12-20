namespace AtlasForge.Tests;

public class ImageryTests
{
    [Theory]
    [InlineData(0, 15.5)]
    [InlineData(48.8583, 18.4)]
    [InlineData(-67.3, 23)]
    public void DragConvertsToGroundMetresWithoutMovingCamera(double latitude, double zoom)
    {
        var center = Mercator.Project(latitude, 2.2945);
        var camera = new Camera
        {
            Center = center,
            Zoom = zoom,
            Size = new(1100, 800),
        };
        var pixels = new Point(15.25, -32.5);
        var offset = new ImageryOffset().Drag(pixels, camera);
        Assert.True(offset.East > 0 && offset.North > 0);
        var shift = offset.Project(center);
        Assert.Equal(pixels.X, shift.X * camera.Scale, 8);
        Assert.Equal(pixels.Y, shift.Y * camera.Scale, 8);
        Assert.Equal(center, camera.Center);
        camera.Zoom--;
        Assert.Equal(pixels.X / 2, offset.Project(center).X * camera.Scale, 8);
    }

    [Fact]
    public void ShiftedCoverageFetchesTilesFromOppositeSide()
    {
        var camera = new Camera
        {
            Center = new(1280, 1280),
            Size = new(512, 512),
            Zoom = 16,
        };
        var tiles = ImageryLayer.Coverage(camera, new(256, -256)).ToHashSet();
        Assert.True(tiles.SetEquals([new(16, 3, 5), new(16, 4, 5), new(16, 3, 6), new(16, 4, 6)]));
    }

    [Fact]
    public void DeepZoomEnlargesAvailableImagery()
    {
        var camera = new Camera
        {
            Center = Mercator.Project(33, 42),
            Size = new(1440, 900),
            Zoom = 23,
        };
        var tiles = ImageryLayer.Coverage(camera, default).ToList();
        Assert.NotEmpty(tiles);
        Assert.All(tiles, k => Assert.Equal(19, k.Z));
    }

    [Fact]
    public void ReturningToNearbyImageryKeepsTilesRegardlessOfInsertionOrder()
    {
        var visible = new Raster(16, 10, 10);
        var nearby = new Raster(16, 9, 10);
        var far = new Raster(16, 25, 30);
        var cached = new HashSet<Raster> { nearby, visible, far };
        cached.ExceptWith(ImageryLayer.Evictions(cached, [visible], visible.Bounds, 16, 1));
        Assert.True(cached.SetEquals([visible, nearby]));
        Assert.Empty(ImageryLayer.Evictions(cached, [nearby], nearby.Bounds, 16, 1));
    }

    [Fact]
    public void CacheProtectsFallbacksAndOnlyCountsDownloadedTiles()
    {
        var tile = new Raster(18, 32, 32);
        var nearby = new Raster(18, 33, 32);
        var distant = new Raster(18, 50, 50);
        var evicted = ImageryLayer.Evictions(
            [tile.Parent, nearby, distant, distant.Parent],
            [tile.Parent, tile],
            tile.Bounds,
            18,
            1
        );
        Assert.True(evicted.ToHashSet().SetEquals([distant, distant.Parent]));
    }

    [Fact]
    public void ZoomingBackKeepsNearbyResolutionBeforeUnrelatedZoomLevels()
    {
        var tile = new Raster(19, 200, 200);
        var coarse = tile.Parent.Parent.Parent;
        Assert.Equal(
            coarse,
            Assert.Single(ImageryLayer.Evictions([tile, tile.Parent, coarse], [tile], tile.Bounds, 19, 1))
        );
    }

    [Fact]
    public void ArcGisUsesRowBeforeColumn()
    {
        Assert.Equal(
            "https://services.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/18/12/34?blankTile=false",
            ImageryLayer.Url(new(18, 34, 12))
        );
    }
}
