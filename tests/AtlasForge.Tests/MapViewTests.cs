namespace AtlasForge.Tests;

public class MapViewTests
{
    [Theory]
    [InlineData(0.5, 1)]
    [InlineData(19.99, 10)]
    [InlineData(20, 20)]
    [InlineData(49.99, 20)]
    [InlineData(50, 50)]
    [InlineData(999.99, 500)]
    [InlineData(1000, 1000)]
    [InlineData(50_000_000, 20_000_000)]
    public void ScaleBarUsesStandardDistances(double availableMeters, int expected)
    {
        Assert.Equal(expected, Scale.Distance(availableMeters));
    }

    [Fact]
    public void FeatureLinksUsePublishedObjectTypeAndId()
    {
        Assert.Equal("https://www.openstreetmap.org/node/42", WebMap.FeatureLink(Key.N(42))?.AbsoluteUri);
        Assert.Equal(
            "https://www.openstreetmap.org/way/42",
            WebMap.FeatureLink(new(Kind.Way, 42))?.AbsoluteUri
        );
        Assert.Null(WebMap.FeatureLink(Key.N(-1)));
        Assert.Null(WebMap.FeatureLink(null));
    }

    [Fact]
    public void WebMapsUseTheCurrentCameraForEachLink()
    {
        var camera = new Camera { Center = Mercator.Project(-33.865143, 151.2099), Zoom = 16.75 };
        Assert.Equal(
            new[]
            {
                "https://www.openstreetmap.org/#map=16.75/-33.8651430/151.2099000",
                "https://rapideditor.org/edit#map=16.75/-33.8651430/151.2099000",
                "https://www.openstreetmap.org/edit?editor=id#map=16.75/-33.8651430/151.2099000",
            },
            WebMap.Sites.Select(site => site.Location(camera).AbsoluteUri)
        );

        camera.Center = Mercator.Project(41.5868, -93.625);
        camera.Zoom = 5;
        Assert.All(WebMap.Sites, site =>
            Assert.Equal("#map=5/41.5868000/-93.6250000", site.Location(camera).Fragment)
        );
    }

    [Fact]
    public void OpeningALocalMapShowsItsNodesInTheViewport()
    {
        var camera = new Camera { Size = new(1200, 800), Zoom = 19 };
        var doc = new Document();
        var a = new Feature(Key.N(1), 1, new(800000, 900000), [], new());
        var b = new Feature(Key.N(2), 1, new(801000, 902000), [], new());
        doc.Merge([a, b]);

        FilesPlugin.FrameDocument(camera, FilesPlugin.DocumentExtent(doc)!.Value);
        camera.Constrain();

        Assert.Equal(new Point(800500, 901000), camera.Center);
        Assert.True(camera.View.Contains(a.Position));
        Assert.True(camera.View.Contains(b.Position));
    }

    [Fact]
    public void FreshCameraFitsWholeWorld()
    {
        var camera = new Camera { Size = new(1070, 804) };
        camera.Constrain();
        Assert.Equal(camera.WorldZoom, camera.Zoom);
        Assert.Equal(Mercator.Project(0, 0), camera.Center);
        Assert.True(new LivePlugin().UseOverview(camera));
        var tiles = Raster.Visible(camera.View, 2).ToArray();
        Assert.Equal(16, tiles.Length);
        Assert.Equal(16, tiles.Distinct().Count());
    }

    [Theory]
    [InlineData(15.49, true)]
    [InlineData(15.5, false)]
    [InlineData(19, false)]
    public void TileSwitchHonorsEditingBoundary(double zoom, bool tiles) =>
        Assert.Equal(tiles, new LivePlugin().UseOverview(new Camera { Zoom = zoom }));

    [Theory]
    [InlineData(-33.87, 151.21, 12.75)]
    [InlineData(48.85, 2.29, 18.35)]
    public void SavedViewRoundTripsAfterReplacingExistingFile(double lat, double lon, double zoom)
    {
        var path = Path.GetTempFileName();
        try
        {
            var c = new Camera { Center = Mercator.Project(lat, lon), Zoom = zoom };
            Assert.True(new MapView(0, 0, 10).Save(path));
            Assert.True(MapView.From(c).Save(path));
            var restored = Assert.IsType<MapView>(MapView.Read(path));
            Assert.Equal(zoom, restored.Zoom);
            Assert.Equal(lat, restored.Latitude, 8);
            Assert.Equal(lon, restored.Longitude, 8);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"Latitude":45,"Zoom":18}""")]
    [InlineData("""{"Latitude":99,"Longitude":0,"Zoom":18}""")]
    [InlineData("""{"Latitude":0,"Longitude":0,"Zoom":24}""")]
    public void InvalidSettingsDoNotSelectAnAccidentalLocation(string json)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json);
            Assert.Null(MapView.Read(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void PointerStaysOverSameCoordinatesAcrossZoomBoundary()
    {
        var c = new Camera { Size = new(1200, 800), Zoom = 14 };
        Point pointer = new(140, 250);
        var world = c.World(pointer);
        c.ZoomAt(pointer, 3.45);
        Assert.Equal(world.X, c.World(pointer).X, 6);
        Assert.Equal(world.Y, c.World(pointer).Y, 6);
    }
}
