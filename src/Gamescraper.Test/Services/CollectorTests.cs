namespace Gamescraper.Test;

public class CollectorTests
{
    string _path = "";

    [SetUp] public void SetUp() => _path = TestSupport.TempDatabasePath();
    [TearDown] public void TearDown() => TestSupport.Cleanup(_path);

    Collector Create(Database database, FakeHandler handler)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var steam = new SteamClient(TestSupport.Config(), httpClient, (_, _) => Task.CompletedTask);
        return new Collector(database, steam);
    }

    string Status() => TestSupport.Text(_path, "SELECT status FROM collections");

    [Test]
    public async Task All_requests_succeeding_completes_and_stores_raw_bodies()
    {
        using var database = new Database(_path);
        const string owned = "{\"response\":{\"game_count\":0}}";
        var handler = new FakeHandler().Respond(HttpStatusCode.OK, owned).Respond(HttpStatusCode.OK, "{\"response\":{}}");

        await Create(database, handler).RunAsync(CancellationToken.None);

        Assert.That(Status(), Is.EqualTo("completed"));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(2));
        Assert.That(TestSupport.Text(_path,
            "SELECT response FROM raw_responses WHERE endpoint LIKE '%GetOwnedGames%'"), Is.EqualTo(owned));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM collections WHERE completed_at IS NOT NULL"), Is.EqualTo(1));
    }

    [Test]
    public async Task One_failure_gives_partial_and_keeps_the_successful_response()
    {
        using var database = new Database(_path);
        var handler = new FakeHandler().Respond(HttpStatusCode.OK, "{}").Respond(HttpStatusCode.Forbidden);

        await Create(database, handler).RunAsync(CancellationToken.None);

        Assert.That(Status(), Is.EqualTo("partial"));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(1));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM failed_requests"), Is.EqualTo(1));
    }

    [Test]
    public async Task All_failing_gives_failed_and_stores_no_responses()
    {
        using var database = new Database(_path);
        var handler = new FakeHandler().Respond(HttpStatusCode.Unauthorized).Respond(HttpStatusCode.Unauthorized);

        await Create(database, handler).RunAsync(CancellationToken.None);

        Assert.That(Status(), Is.EqualTo("failed"));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(0));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM failed_requests"), Is.EqualTo(2));
    }

    [Test]
    public async Task Failed_run_does_not_touch_data_from_earlier_collections()
    {
        using var database = new Database(_path);
        await Create(database, new FakeHandler().Respond(HttpStatusCode.OK, "{\"day\":1}").Respond(HttpStatusCode.OK, "{}"))
            .RunAsync(CancellationToken.None);

        await Create(database, new FakeHandler().Respond(HttpStatusCode.Unauthorized).Respond(HttpStatusCode.Unauthorized))
            .RunAsync(CancellationToken.None);

        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(2));
        Assert.That(TestSupport.Text(_path,
            "SELECT response FROM raw_responses WHERE endpoint LIKE '%GetOwnedGames%'"), Is.EqualTo("{\"day\":1}"));
    }

    [Test]
    public async Task Second_successful_run_on_the_same_day_replaces_the_first()
    {
        using var database = new Database(_path);
        await Create(database, new FakeHandler().Respond(HttpStatusCode.OK, "{\"run\":1}").Respond(HttpStatusCode.OK, "{}"))
            .RunAsync(CancellationToken.None);

        await Create(database, new FakeHandler().Respond(HttpStatusCode.OK, "{\"run\":2}").Respond(HttpStatusCode.OK, "{}"))
            .RunAsync(CancellationToken.None);

        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM collections"), Is.EqualTo(1));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(2));
        Assert.That(TestSupport.Text(_path,
            "SELECT response FROM raw_responses WHERE endpoint LIKE '%GetOwnedGames%'"), Is.EqualTo("{\"run\":2}"));
    }

    [Test]
    public async Task Cancellation_leaves_collection_running_for_later_cleanup()
    {
        using var database = new Database(_path);
        using var cancellationTokenSource = new CancellationTokenSource();
        cancellationTokenSource.Cancel();
        var handler = new FakeHandler().Throw(new TaskCanceledException("c", null, cancellationTokenSource.Token));

        await Assert.ThrowsAsync<TaskCanceledException>(() => Create(database, handler).RunAsync(cancellationTokenSource.Token));

        Assert.That(Status(), Is.EqualTo("running"));
        Assert.That(database.MarkStaleRunningAsInterrupted(), Is.EqualTo(1));
    }
}
