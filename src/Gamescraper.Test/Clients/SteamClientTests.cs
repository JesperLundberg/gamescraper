namespace Gamescraper.Test;

public class SteamClientTests
{
    const string Endpoint = "IPlayerService/GetOwnedGames/v1";

    static (SteamClient Client, List<TimeSpan> Delays) Create(FakeHandler handler, string key = "secret-key")
    {
        var delays = new List<TimeSpan>();
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var client = new SteamClient(TestSupport.Config(key), httpClient, (delay, _) => { delays.Add(delay); return Task.CompletedTask; });
        return (client, delays);
    }

    [Test]
    public async Task Success_returns_body_unchanged()
    {
        const string body = "{ \"response\":{} }\n";
        var (client, _) = Create(new FakeHandler().Respond(HttpStatusCode.OK, body));

        var result = await client.GetAsync(Endpoint, "", CancellationToken.None);

        Assert.That(result.Ok, Is.True);
        Assert.That(result.Body, Is.EqualTo(body));
        Assert.That(result.Attempts, Is.EqualTo(1));
    }

    [Test]
    public async Task Request_url_contains_key_steamid_and_extra_query()
    {
        var handler = new FakeHandler().Respond(HttpStatusCode.OK, "{}");
        var (client, _) = Create(handler);

        await client.GetAsync(Endpoint, "&include_appinfo=1", CancellationToken.None);

        Assert.That(handler.Urls.Single(), Does.Contain("key=secret-key").And.Contain("steamid=76561190000000000")
            .And.Contain("&include_appinfo=1"));
    }

    [TestCase(HttpStatusCode.TooManyRequests)]
    [TestCase(HttpStatusCode.InternalServerError)]
    [TestCase(HttpStatusCode.ServiceUnavailable)]
    public async Task Transient_status_is_retried_until_success(HttpStatusCode transient)
    {
        var handler = new FakeHandler().Respond(transient).Respond(transient).Respond(HttpStatusCode.OK, "{}");
        var (client, delays) = Create(handler);

        var result = await client.GetAsync(Endpoint, "", CancellationToken.None);

        Assert.That(result.Ok, Is.True);
        Assert.That(result.Attempts, Is.EqualTo(3));
        Assert.That(delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15) }));
    }

    [TestCase(HttpStatusCode.Unauthorized)]
    [TestCase(HttpStatusCode.Forbidden)]
    [TestCase(HttpStatusCode.NotFound)]
    public async Task Client_error_is_not_retried(HttpStatusCode status)
    {
        var handler = new FakeHandler().Respond(status);
        var (client, delays) = Create(handler);

        var result = await client.GetAsync(Endpoint, "", CancellationToken.None);

        Assert.That(result.Ok, Is.False);
        Assert.That(result.HttpStatus, Is.EqualTo((int)status));
        Assert.That(result.Attempts, Is.EqualTo(1));
        Assert.That(handler.Urls, Has.Count.EqualTo(1));
        Assert.That(delays, Is.Empty);
    }

    [Test]
    public async Task Gives_up_after_four_attempts()
    {
        var handler = new FakeHandler();
        for (var i = 0; i < 4; i++)
        {
            handler.Respond(HttpStatusCode.InternalServerError);
        }
        var (client, delays) = Create(handler);

        var result = await client.GetAsync(Endpoint, "", CancellationToken.None);

        Assert.That(result.Ok, Is.False);
        Assert.That(result.Body, Is.Null);
        Assert.That(result.Attempts, Is.EqualTo(4));
        Assert.That(result.HttpStatus, Is.EqualTo(500));
        Assert.That(delays, Has.Count.EqualTo(3));
    }

    [Test]
    public async Task Retry_after_header_overrides_backoff()
    {
        var handler = new FakeHandler()
            .Respond(HttpStatusCode.TooManyRequests, retryAfter: TimeSpan.FromSeconds(42))
            .Respond(HttpStatusCode.OK, "{}");
        var (client, delays) = Create(handler);

        await client.GetAsync(Endpoint, "", CancellationToken.None);

        Assert.That(delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(42) }));
    }

    [Test]
    public async Task Timeout_is_retried()
    {
        var handler = new FakeHandler().Throw(new TaskCanceledException("timeout")).Respond(HttpStatusCode.OK, "{}");
        var (client, _) = Create(handler);

        var result = await client.GetAsync(Endpoint, "", CancellationToken.None);

        Assert.That(result.Ok, Is.True);
        Assert.That(result.Attempts, Is.EqualTo(2));
    }

    [Test]
    public async Task Cancellation_by_caller_is_not_swallowed()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        cancellationTokenSource.Cancel();
        var handler = new FakeHandler().Throw(new TaskCanceledException("cancelled", null, cancellationTokenSource.Token));
        var (client, _) = Create(handler);

        await Assert.ThrowsAsync<TaskCanceledException>(() => client.GetAsync(Endpoint, "", cancellationTokenSource.Token));
    }

    [Test]
    public async Task Api_key_is_scrubbed_from_network_errors()
    {
        var handler = new FakeHandler();
        for (var i = 0; i < 4; i++)
        {
            handler.Throw(new HttpRequestException("failed for https://x/?key=secret-key&steamid=1"));
        }
        var (client, _) = Create(handler);

        var result = await client.GetAsync(Endpoint, "", CancellationToken.None);

        Assert.That(result.Ok, Is.False);
        Assert.That(result.Error, Does.Not.Contain("secret-key"));
        Assert.That(result.Error, Does.Contain("***"));
    }
}
