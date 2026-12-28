namespace AtlasForge.Tests;

public class SearchTests
{
    const string Kansas = """
        {"features":[
          {"properties":{"name":"Kansas City","state":"Missouri","country":"United States","type":"city","extent":[-94.77,39.36,-94.38,38.82]},"geometry":{"coordinates":[-94.58,39.1]}},
          {"properties":{"name":"Kansas","state":"Oklahoma","type":"city","osm_value":"town"},"geometry":{"coordinates":[-94.8,36.2]}},
          {"properties":{"name":"Kansas","country":"United States","type":"state","extent":[-102.05,40.01,-94.59,36.99]},"geometry":{"coordinates":[-98.58,38.27]}}
        ]}
        """;

    [Fact]
    public void ExactStateBeatsNearbyTownAndPartialCity()
    {
        var results = Place.Order(Place.Parse(Kansas), "kAnSaS", Mercator.Project(36.2, -94.8));
        Assert.Equal(["State", "Town", "City"], results.Select(r => r.Kind));
        Assert.Equal("United States", results[0].Context);
        Assert.Equal("Missouri, United States", results[2].Context);
    }

    [Fact]
    public void MapCenterOnlyBreaksTiesWithinExactPlaceRanks()
    {
        Place[] places =
        [
            new("Georgia", "Vermont", "Town", default, Mercator.Project(44.7, -73.1)),
            new("Georgia", "Indiana", "Town", default, Mercator.Project(38.7, -86.3)),
            new("Georgia", "USA", "State", default, Mercator.Project(33, -83)),
            new("Georgia", "", "Country", default, Mercator.Project(42, 43)),
        ];
        string[] Ranked(Point? center) =>
            Place.Order(places, "Georgia", center).Select(p => p.Context).ToArray();
        Assert.Equal(["", "USA", "Vermont", "Indiana"], Ranked(null));
        Assert.Equal(["", "USA", "Indiana", "Vermont"], Ranked(Mercator.Project(39, -86)));
        Assert.Equal(["", "USA", "Vermont", "Indiana"], Ranked(Mercator.Project(45, -73)));
    }

    [Fact]
    public void RequestsVaryByApproximateViewWithoutRestrictingResults()
    {
        var center = Mercator.Project(36.21234, -94.7981);
        var url = PlaceLookup.SearchUri("A & B", center, 10.9);
        Assert.Contains("q=A%20%26%20B", url.Query);
        Assert.Contains("lat=36.21&lon=-94.80&zoom=10", url.Query);
        Assert.DoesNotContain("bbox", url.Query);
        Assert.NotEqual(url, PlaceLookup.SearchUri("A & B", Mercator.Project(50, 10), 10.9));
        Assert.DoesNotContain("lat=", PlaceLookup.SearchUri("A & B", null, 1).Query);
    }

    [Theory]
    [InlineData("Kansas", 650, 920, 36.99, 40.01, -102.05, -94.59)]
    [InlineData("Kansas City", 1200, 600, 38.82, 39.36, -94.77, -94.38)]
    public void FitsEntirePlaceWithPadding(
        string query,
        int width,
        int height,
        double south,
        double north,
        double west,
        double east
    )
    {
        var camera = new Camera { Size = new(width, height) };
        Place.Order(Place.Parse(Kansas), query, null)[0].Fit(camera);
        var start = camera.Screen(Mercator.Project(north, west));
        var end = camera.Screen(Mercator.Project(south, east));
        Assert.True(start.X > 0 && start.Y > 0 && end.X < width && end.Y < height);
        Assert.Equal(width, start.X + end.X, 5);
        Assert.Equal(height, start.Y + end.Y, 5);
        Assert.Equal(
            MapDefaults.FitPaddingFactor,
            Math.Max((end.X - start.X) / width, (end.Y - start.Y) / height),
            5
        );
    }

    [Fact]
    public void IgnoresInvalidExtentsAndOpensPointAtEditingZoom()
    {
        var places = Place.Parse(
            """
            {"features":[
              {"properties":{"name":"Bad","extent":[-100,99,1,0]},"geometry":{"coordinates":[0,0]}},
              {"properties":{"name":"Bad","extent":[1,0,0,0]},"geometry":{"coordinates":[0,0]}},
              {"properties":{"name":"Bad","extent":"unknown"},"geometry":{"coordinates":[0,0]}},
              {"properties":{"name":"Bad","extent":[1,0,null,0]},"geometry":{"coordinates":[0,0]}},
              {"properties":{"name":"Bad"},"geometry":{"coordinates":["x",0]}},
              {"properties":{"name":"Bad"},"geometry":{"coordinates":{}}},
              {"properties":{"street":"Baker Street","housenumber":"221B","city":"London"},"geometry":{"coordinates":[-0.16,51.52]}}
            ]}
            """
        );
        var camera = new Camera { Size = new(900, 700) };
        var address = Assert.Single(places);
        Assert.Equal("221B Baker Street", address.Name);
        address.Fit(camera);
        Assert.Equal(MapDefaults.DetailZoom, camera.Zoom);
        Assert.Equal(Mercator.Project(51.52, -0.16), camera.Center);
    }
}
