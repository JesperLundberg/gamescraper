using Microsoft.Data.Sqlite;

namespace Gamescraper.Test;

static class TestSupport
{
    public static Config Config(string key = "secret-key") =>
        new(key, "76561190000000000", "unused", new TimeOnly(3, 0));

    public static string TempDbPath() =>
        Path.Combine(Path.GetTempPath(), $"gs-{Guid.NewGuid():N}.sqlite");

    public static long Scalar(string dbPath, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    public static string Text(string dbPath, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return (string)cmd.ExecuteScalar()!;
    }

    public static void Cleanup(string dbPath)
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in Directory.GetFiles(Path.GetDirectoryName(dbPath)!, Path.GetFileName(dbPath) + "*"))
        {
            File.Delete(f);
        }
    }
}

/// <summary>Returns queued responses (or throws queued exceptions) and records requests.</summary>
sealed class FakeHandler : HttpMessageHandler
{
    readonly Queue<Func<HttpResponseMessage>> _responses = new();
    public List<string> Urls { get; } = [];

    public FakeHandler Respond(HttpStatusCode status, string body = "", TimeSpan? retryAfter = null)
    {
        _responses.Enqueue(() =>
        {
            var r = new HttpResponseMessage(status) { Content = new StringContent(body) };
            if (retryAfter is { } d)
            {
                r.Headers.RetryAfter = new RetryConditionHeaderValue(d);
            }
            return r;
        });
        return this;
    }

    public FakeHandler Throw(Exception e)
    {
        _responses.Enqueue(() => throw e);
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Urls.Add(request.RequestUri!.ToString());
        return Task.FromResult(_responses.Dequeue()());
    }
}
