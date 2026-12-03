namespace Gamescraper.Test;

public class CollectorTests
{
    string _path = "";

    [SetUp] public void SetUp() => _path = TestSupport.TempDbPath();
    [TearDown] public void TearDown() => TestSupport.Cleanup(_path);

    Collector Create(Database db, FakeHandler handler)
    {
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var steam = new SteamClient(TestSupport.Config(), http, (_, _) => Task.CompletedTask);
        return new Collector(db, steam);
    }

    string Status() => TestSupport.Text(_path, "SELECT status FROM collections");

    [Test]
    public async Task All_requests_succeeding_completes_and_stores_raw_bodies()
    {
        using var db = new Database(_path);
        const string owned = "{\"response\":{\"game_count\":0}}";
        var handler = new FakeHandler().Respond(HttpStatusCode.OK, owned).Respond(HttpStatusCode.OK, "{\"response\":{}}");

        await Create(db, handler).RunAsync(CancellationToken.None);

        Assert.That(Status(), Is.EqualTo("completed"));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(2));
        Assert.That(TestSupport.Text(_path,
            "SELECT response FROM raw_responses WHERE endpoint LIKE '%GetOwnedGames%'"), Is.EqualTo(owned));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM collections WHERE completed_at IS NOT NULL"), Is.EqualTo(1));
    }

    [Test]
    public async Task One_failure_gives_partial_and_keeps_the_successful_response()
    {
        using var db = new Database(_path);
        var handler = new FakeHandler().Respond(HttpStatusCode.OK, "{}").Respond(HttpStatusCode.Forbidden);

        await Create(db, handler).RunAsync(CancellationToken.None);

        Assert.That(Status(), Is.EqualTo("partial"));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(1));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM failed_requests"), Is.EqualTo(1));
    }

    [Test]
    public async Task All_failing_gives_failed_and_stores_no_responses()
    {
        using var db = new Database(_path);
        var handler = new FakeHandler().Respond(HttpStatusCode.Unauthorized).Respond(HttpStatusCode.Unauthorized);

        await Create(db, handler).RunAsync(CancellationToken.None);

        Assert.That(Status(), Is.EqualTo("failed"));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(0));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM failed_requests"), Is.EqualTo(2));
    }

    [Test]
    public async Task Failed_run_does_not_touch_data_from_earlier_collections()
    {
        using var db = new Database(_path);
        await Create(db, new FakeHandler().Respond(HttpStatusCode.OK, "{\"day\":1}").Respond(HttpStatusCode.OK, "{}"))
            .RunAsync(CancellationToken.None);

        await Create(db, new FakeHandler().Respond(HttpStatusCode.Unauthorized).Respond(HttpStatusCode.Unauthorized))
            .RunAsync(CancellationToken.None);

        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(2));
        Assert.That(TestSupport.Text(_path,
            "SELECT response FROM raw_responses WHERE endpoint LIKE '%GetOwnedGames%'"), Is.EqualTo("{\"day\":1}"));
    }

    [Test]
    public async Task Cancellation_leaves_collection_running_for_later_cleanup()
    {
        using var db = new Database(_path);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var handler = new FakeHandler().Throw(new TaskCanceledException("c", null, cts.Token));

        await Assert.ThrowsAsync<TaskCanceledException>(() => Create(db, handler).RunAsync(cts.Token));

        Assert.That(Status(), Is.EqualTo("running"));
        Assert.That(db.MarkStaleRunningAsInterrupted(), Is.EqualTo(1));
    }
}
