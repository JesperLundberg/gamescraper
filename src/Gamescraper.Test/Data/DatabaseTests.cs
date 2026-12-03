namespace Gamescraper.Test;

public class DatabaseTests
{
    string _path = "";

    [SetUp] public void SetUp() => _path = TestSupport.TempDbPath();
    [TearDown] public void TearDown() => TestSupport.Cleanup(_path);

    [Test]
    public void Duplicate_success_for_same_collection_endpoint_and_app_is_ignored_and_first_is_kept()
    {
        using var db = new Database(_path);
        var id = db.StartCollection();

        db.SaveResponse(id, "ep", 10, "first");
        db.SaveResponse(id, "ep", 10, "second");

        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(1));
        Assert.That(TestSupport.Text(_path, "SELECT response FROM raw_responses"), Is.EqualTo("first"));
    }

    [Test]
    public void Duplicate_check_also_applies_when_appid_is_null()
    {
        using var db = new Database(_path);
        var id = db.StartCollection();

        db.SaveResponse(id, "ep", null, "a");
        db.SaveResponse(id, "ep", null, "b");

        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(1));
    }

    [Test]
    public void Same_request_in_different_collections_is_kept_as_history()
    {
        using var db = new Database(_path);
        db.SaveResponse(db.StartCollection(), "ep", null, "day1");
        db.SaveResponse(db.StartCollection(), "ep", null, "day2");

        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(2));
    }

    [Test]
    public void Response_body_is_stored_unmodified()
    {
        using var db = new Database(_path);
        const string body = "{ \"response\" :{\"games\":[ ] }}\n";

        db.SaveResponse(db.StartCollection(), "ep", null, body);

        Assert.That(TestSupport.Text(_path, "SELECT response FROM raw_responses"), Is.EqualTo(body));
    }

    [Test]
    public void Failures_are_stored_separately_from_responses()
    {
        using var db = new Database(_path);
        db.SaveFailure(db.StartCollection(), "ep", null, 500, "HTTP 500", 4);

        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM failed_requests"), Is.EqualTo(1));
        Assert.That(TestSupport.Scalar(_path, "SELECT COUNT(*) FROM raw_responses"), Is.EqualTo(0));
    }

    [Test]
    public void Stale_running_collections_are_marked_interrupted()
    {
        using var db = new Database(_path);
        var running = db.StartCollection();
        var done = db.StartCollection();
        db.FinishCollection(done, "completed");

        Assert.That(db.MarkStaleRunningAsInterrupted(), Is.EqualTo(1));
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
        using var db = new Database(_path);
        var id = db.StartCollection();
        if (status != "running")
        {
            db.FinishCollection(id, status);
        }

        Assert.That(db.HasSuccessfulCollectionSince(DateTimeOffset.UtcNow.AddHours(-1)), Is.EqualTo(expected));
    }

    [Test]
    public void HasSuccessfulCollectionSince_ignores_collections_before_cutoff()
    {
        using var db = new Database(_path);
        db.FinishCollection(db.StartCollection(), "completed");

        Assert.That(db.HasSuccessfulCollectionSince(DateTimeOffset.UtcNow.AddHours(1)), Is.False);
    }
}
