namespace Gamescraper.Test;

public class DatabaseTests
{
    string _path = "";

    [SetUp] public void SetUp() => _path = TestSupport.TempDatabasePath();
    [TearDown] public void TearDown() => TestSupport.Cleanup(_path);

    string StartCollectionAt(Database database, DateTimeOffset startedAt, string status = "completed")
    {
        var id = database.StartCollection();
        database.SaveResponse(id, "endpoint", null, "body");
        database.SaveFailure(id, "other-endpoint", null, 500, "HTTP 500", 4);
        database.FinishCollection(id, status);
        TestSupport.Execute(_path,
            $"UPDATE collections SET started_at='{startedAt.ToUniversalTime():o}' WHERE id='{id}'");
        return id;
    }

    [Test]
    public void Earlier_collection_from_same_day_is_deleted_with_its_responses_and_failures()
    {
        using var database = new Database(_path);
        StartCollectionAt(database, DateTimeOffset.UtcNow.AddSeconds(-1));
        var latest = StartCollectionAt(database, DateTimeOffset.UtcNow);

        database.DeleteEarlierCollectionsFromSameDay(latest);

        Assert.That(TestSupport.Text(_path, "SELECT id FROM collections"), Is.EqualTo(latest));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(1));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM failed_requests"), Is.EqualTo(1));
    }

    [Test]
    public void Collection_from_an_earlier_day_is_kept()
    {
        using var database = new Database(_path);
        StartCollectionAt(database, DateTimeOffset.UtcNow.AddDays(-2));
        var latest = StartCollectionAt(database, DateTimeOffset.UtcNow);

        database.DeleteEarlierCollectionsFromSameDay(latest);

        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM collections"), Is.EqualTo(2));
    }

    [Test]
    public void Running_collection_from_same_day_is_kept()
    {
        using var database = new Database(_path);
        StartCollectionAt(database, DateTimeOffset.UtcNow.AddSeconds(-1), status: "running");
        var latest = StartCollectionAt(database, DateTimeOffset.UtcNow);

        database.DeleteEarlierCollectionsFromSameDay(latest);

        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM collections"), Is.EqualTo(2));
    }

    [Test]
    public void Duplicate_success_for_same_collection_endpoint_and_app_is_ignored_and_first_is_kept()
    {
        using var database = new Database(_path);
        var id = database.StartCollection();

        database.SaveResponse(id, "endpoint", 10, "first");
        database.SaveResponse(id, "endpoint", 10, "second");

        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(1));
        Assert.That(TestSupport.Text(_path, "SELECT response FROM raw_responses"), Is.EqualTo("first"));
    }

    [Test]
    public void Duplicate_check_also_applies_when_appid_is_null()
    {
        using var database = new Database(_path);
        var id = database.StartCollection();

        database.SaveResponse(id, "endpoint", null, "a");
        database.SaveResponse(id, "endpoint", null, "b");

        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(1));
    }

    [Test]
    public void Same_request_in_different_collections_is_kept_as_history()
    {
        using var database = new Database(_path);
        database.SaveResponse(database.StartCollection(), "endpoint", null, "day1");
        database.SaveResponse(database.StartCollection(), "endpoint", null, "day2");

        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(2));
    }

    [Test]
    public void Response_body_is_stored_unmodified()
    {
        using var database = new Database(_path);
        const string body = "{ \"response\" :{\"games\":[ ] }}\n";

        database.SaveResponse(database.StartCollection(), "endpoint", null, body);

        Assert.That(TestSupport.Text(_path, "SELECT response FROM raw_responses"), Is.EqualTo(body));
    }

    [Test]
    public void Failures_are_stored_separately_from_responses()
    {
        using var database = new Database(_path);
        database.SaveFailure(database.StartCollection(), "endpoint", null, 500, "HTTP 500", 4);

        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM failed_requests"), Is.EqualTo(1));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(0));
    }

    [Test]
    public void Stale_running_collections_are_marked_interrupted()
    {
        using var database = new Database(_path);
        var running = database.StartCollection();
        var done = database.StartCollection();
        database.FinishCollection(done, "completed");

        Assert.That(database.MarkStaleRunningAsInterrupted(), Is.EqualTo(1));
        Assert.That(TestSupport.Text(_path, $"SELECT status FROM collections WHERE id='{running}'"), Is.EqualTo("interrupted"));
        Assert.That(TestSupport.Text(_path, $"SELECT status FROM collections WHERE id='{done}'"), Is.EqualTo("completed"));
    }

    [TestCase("completed", true)]
    [TestCase("partial", true)]
    [TestCase("failed", false)]
    [TestCase("interrupted", false)]
    [TestCase("running", false)]
    public void HasSuccessfulCollectionSince_only_counts_collections_that_stored_data(string status, bool expected)
    {
        using var database = new Database(_path);
        var id = database.StartCollection();
        if (status != "running")
        {
            database.FinishCollection(id, status);
        }

        Assert.That(database.HasSuccessfulCollectionSince(DateTimeOffset.UtcNow.AddHours(-1)), Is.EqualTo(expected));
    }

    [Test]
    public void HasSuccessfulCollectionSince_ignores_collections_before_cutoff()
    {
        using var database = new Database(_path);
        database.FinishCollection(database.StartCollection(), "completed");

        Assert.That(database.HasSuccessfulCollectionSince(DateTimeOffset.UtcNow.AddHours(1)), Is.False);
    }
}
