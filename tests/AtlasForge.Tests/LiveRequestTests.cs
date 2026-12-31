using System.Net;

namespace AtlasForge.Tests;

public class LiveRequestTests
{
    sealed class Server(Func<HttpResponseMessage> reply) : HttpMessageHandler
    {
        public Uri? Url { get; private set; }
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Calls++;
            Url = request.RequestUri;
            return Task.FromResult(reply());
        }
    }

    [Theory]
    [InlineData(Kind.Node, "node/1.json")]
    [InlineData(Kind.Way, "way/1/full.json")]
    [InlineData(Kind.Relation, "relation/1/full.json")]
    public async Task PublishedObjectLookupUsesDirectGeometry(Kind kind, string path)
    {
        using var server = new Server(() =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    {"elements":[
                        {"type":"node","id":1,"lat":41,"lon":-93},
                        {"type":"node","id":2,"lat":42,"lon":-93},
                        {"type":"way","id":1,"nodes":[1,2]},
                        {"type":"relation","id":1,"members":[{"type":"way","ref":1,"role":"outer"}]}
                    ]}
                    """
                ),
            }
        );
        using var client = new HttpClient(server);
        var requests = new MapRequests(client, TimeProvider.System);
        var doc = new Document();
        var key = new Key(kind, 1);
        doc.Merge(await requests.FetchObject(key, default));
        Assert.Equal("/api/0.6/" + path, server.Url?.AbsolutePath);
        var part = Assert.Single(Osm.Parts(doc, [key]));
        Assert.Contains(Mercator.Project(41, -93), doc.Index.Shapes[part.Key].Points);
        Assert.False(doc.Dirty);
    }

    [Fact]
    public async Task DeletedObjectsAndLocalIdsNeverTriggerAreaFallback()
    {
        using var server = new Server(() => new(HttpStatusCode.Gone));
        using var client = new HttpClient(server);
        var requests = new MapRequests(client, TimeProvider.System);
        await Assert.ThrowsAsync<InvalidOperationException>(() => requests.FetchObject(Key.N(1), default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => requests.FetchObject(Key.N(-1), default));
        Assert.Equal(1, server.Calls);
    }

    [Fact]
    public async Task AreaHistoryUsesWayVersionsAndComparesAdjacentEdits()
    {
        using var server = new Server(() =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    {"elements":[
                      {"type":"way","id":42,"version":1,"nodes":[1,2,3,1],"tags":{"name":"Old","shop":"yes"}},
                      {"type":"way","id":42,"version":2,"nodes":[1,3,2,1],"tags":{"name":"New","building":"yes"}},
                      {"type":"way","id":42,"version":3,"visible":false},
                      {"type":"way","id":42,"version":4,"nodes":[1,3,2,1]},
                      {"type":"way","id":42,"version":6,"nodes":[1,3,2,1]}]}
                    """
                ),
            }
        );
        using var client = new HttpClient(server);
        var rows = await FeatureHistory.Fetch(client, new(Kind.Way, 42), default);
        Assert.Equal("/api/0.6/way/42/history.json", server.Url?.AbsolutePath);
        Assert.Equal([6, 4, 3, 2, 1], rows.Select(row => row.Version.Version));
        Assert.Contains("Previous version unavailable", FeatureHistory.Details(rows[0]));
        Assert.Contains("Restored", FeatureHistory.Details(rows[1]));
        Assert.Equal("Deleted", Assert.Single(FeatureHistory.Details(rows[2])));
        Assert.Equal("Node references or order changed", Assert.Single(FeatureHistory.Details(rows[3])));
        Assert.Equal<FeatureHistory.TagChange>(
            [new("building", null, "yes"), new("name", "Old", "New"), new("shop", "yes", null)],
            FeatureHistory.Tags(rows[3])
        );
        Assert.Contains("Created", FeatureHistory.Details(rows[4]));
    }

    [Theory]
    [InlineData(429)]
    [InlineData(509)]
    [InlineData(503)]
    public async Task ResumeHonorsCooldownWithoutSendingAnotherRequest(int status)
    {
        using var server = new Server(() =>
            new((HttpStatusCode)status)
            {
                Headers = { RetryAfter = new(TimeSpan.FromMinutes(4)) },
                Content = new StringContent("Please wait"),
            }
        );
        using var client = new HttpClient(server);
        var requests = new MapRequests(client, TimeProvider.System);
        var start = DateTimeOffset.UtcNow;
        for (int i = 0; i < 2; i++)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                requests.Fetch(default, default)
            );
            Assert.Contains($"HTTP {status}", error.Message);
            Assert.Contains("Please wait", error.Message);
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => requests.FetchObject(Key.N(1), default));
        Assert.Equal(1, server.Calls);
        Assert.True(requests.RetryAt >= start.AddMinutes(4));
    }

    [Fact]
    public void SupportsAbsoluteRetryDateAndDefaultLimitDelay()
    {
        var now = DateTimeOffset.UnixEpoch;
        using var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        Assert.Equal(now.AddMinutes(1), MapRequests.Backoff(response, now));
        response.Headers.RetryAfter = new(now.AddHours(1));
        Assert.Equal(now.AddHours(1), MapRequests.Backoff(response, now));
    }

    sealed class FrozenClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch;

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        ) => new Timer(callback, state, Timeout.Infinite, Timeout.Infinite);
    }

    [Theory]
    [InlineData(400, "The maximum bbox size is limited")]
    [InlineData(400, "You requested too many nodes")]
    [InlineData(413, "")]
    public async Task ManualAreaReportsSizeErrorWithoutSplitting(int status, string reason)
    {
        using var server = new Server(() =>
            new((HttpStatusCode)status) { Content = new StringContent(reason) }
        );
        using var client = new HttpClient(server);
        var requests = new MapRequests(client, TimeProvider.System);
        var camera = new Camera { Zoom = 18, Size = new(800, 600) };
        var northwest = Mercator.Project(41.001, -93.002);
        var southeast = Mercator.Project(41, -93);
        var box = DownloadArea.Rectangle(camera, southeast, camera.Screen(northwest));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => requests.Fetch(box, default));
        Assert.Contains("smaller rectangle", error.Message);
        Assert.Contains(reason, error.Message);
        Assert.Equal(1, server.Calls);
        Assert.Equal(
            "/api/0.6/map.json?bbox=-93.00200000,41.00000000,-93.00000000,41.00100000",
            server.Url?.PathAndQuery
        );
    }

    [Fact]
    public async Task InvalidRequestDoesNotSubdivide()
    {
        using var server = new Server(() =>
            new(HttpStatusCode.BadRequest) { Content = new StringContent("Invalid coordinates") }
        );
        using var client = new HttpClient(server);
        var requests = new MapRequests(client, TimeProvider.System);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            requests.Fetch(default, default, maxSubdivisionDepth: 2)
        );
        Assert.Contains("Invalid coordinates", error.Message);
        Assert.Equal(1, server.Calls);
    }

    [Fact]
    public async Task CancelDuringSpacingSkipsStaleRequest()
    {
        using var server = new Server(() =>
            new(HttpStatusCode.OK) { Content = new StringContent("{\"elements\":[]}") }
        );
        using var client = new HttpClient(server);
        var requests = new MapRequests(client, new FrozenClock());
        await requests.Fetch(default, default);
        using var cancel = new CancellationTokenSource();
        var stale = requests.Fetch(default, cancel.Token);
        Assert.False(stale.IsCompleted);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stale);
        Assert.Equal(1, server.Calls);
    }
}
