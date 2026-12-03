using Microsoft.Data.Sqlite;

namespace Gamescraper.Test;

static class TestSupport
{
    public static Config Config(string key = "secret-key") =>
        new(key, "76561190000000000", "unused", new TimeOnly(3, 0));

    public static string TempDatabasePath() =>
        Path.Combine(Path.GetTempPath(), $"gs-{Guid.NewGuid():N}.sqlite");

    public static long Scalar(string databasePath, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={databasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    public static void Execute(string databasePath, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={databasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public static string Text(string databasePath, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={databasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (string)command.ExecuteScalar()!;
    }

    public static void Cleanup(string databasePath)
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(databasePath)!, Path.GetFileName(databasePath) + "*"))
        {
            File.Delete(file);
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
            var response = new HttpResponseMessage(status) { Content = new StringContent(body) };
            if (retryAfter is { } delay)
            {
                response.Headers.RetryAfter = new RetryConditionHeaderValue(delay);
            }
            return response;
        });
        return this;
    }

    public FakeHandler Throw(Exception exception)
    {
        _responses.Enqueue(() => throw exception);
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Urls.Add(request.RequestUri!.ToString());
        return Task.FromResult(_responses.Dequeue()());
    }
}
