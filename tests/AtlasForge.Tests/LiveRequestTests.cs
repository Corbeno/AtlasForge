using System.Net;
using AtlasForge.Core;
using Xunit;

namespace AtlasForge.Tests;

public class LiveRequestTests
{
    sealed class Server(Func<HttpResponseMessage> reply) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Calls++;
            return Task.FromResult(reply());
        }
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
        Assert.True(requests.RetryAt >= start.AddMinutes(4));
        Assert.Equal(1, server.Calls);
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

    [Fact]
    public async Task InvalidRequestDoesNotSubdivide()
    {
        using var server = new Server(() =>
            new(HttpStatusCode.BadRequest) { Content = new StringContent("Invalid coordinates") }
        );
        using var client = new HttpClient(server);
        var requests = new MapRequests(client, TimeProvider.System);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => requests.Fetch(default, default));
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
        var requests = new MapRequests(client, TimeProvider.System);
        await requests.Fetch(default, default);
        using var cancel = new CancellationTokenSource();
        var stale = requests.Fetch(default, cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stale);
        Assert.Equal(1, server.Calls);
    }
}
