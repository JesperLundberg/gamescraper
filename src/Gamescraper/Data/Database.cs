using Microsoft.Data.Sqlite;

sealed class Database : IDisposable
{
    readonly SqliteConnection _connection;

    public Database(string path)
    {
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { } directory)
        {
            Directory.CreateDirectory(directory);
        }

        _connection = new SqliteConnection($"Data Source={path}");
        _connection.Open();

        // WAL lets a manual `--once` run share the file with the daemon.
        Execute("PRAGMA journal_mode=WAL; PRAGMA busy_timeout=10000;");
        Execute("""
            CREATE TABLE IF NOT EXISTS collections (
                id TEXT PRIMARY KEY,
                started_at TEXT NOT NULL,
                completed_at TEXT NULL,
                status TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS raw_responses (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                collection_id TEXT NOT NULL REFERENCES collections(id),
                collected_at TEXT NOT NULL,
                endpoint TEXT NOT NULL,
                appid INTEGER NULL,
                response TEXT NOT NULL
            );
            -- One successful observation per request per collection; makes repeats safe.
            CREATE UNIQUE INDEX IF NOT EXISTS ux_raw_responses_request
                ON raw_responses (collection_id, endpoint, COALESCE(appid, 0));
            CREATE TABLE IF NOT EXISTS failed_requests (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                collection_id TEXT NOT NULL REFERENCES collections(id),
                failed_at TEXT NOT NULL,
                endpoint TEXT NOT NULL,
                appid INTEGER NULL,
                http_status INTEGER NULL,
                error TEXT NOT NULL,
                attempts INTEGER NOT NULL
            );
            """);
    }

    static string Now() => DateTimeOffset.UtcNow.ToString("o");

    void Execute(string sql, params (string, object?)[] parameters)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
        command.ExecuteNonQuery();
    }

    /// <summary>Collections left 'running' by a crash or restart are closed so history stays honest.</summary>
    public int MarkStaleRunningAsInterrupted() => ExecuteAndCountRows(
        "UPDATE collections SET status='interrupted', completed_at=$timestamp WHERE status='running'",
        ("$timestamp", Now()));

    int ExecuteAndCountRows(string sql, params (string, object?)[] parameters)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
        return command.ExecuteNonQuery();
    }

    public string StartCollection()
    {
        var id = Guid.NewGuid().ToString();
        Execute("INSERT INTO collections (id, started_at, status) VALUES ($id, $timestamp, 'running')",
            ("$id", id), ("$timestamp", Now()));
        return id;
    }

    public void FinishCollection(string id, string status) =>
        Execute("UPDATE collections SET status=$status, completed_at=$timestamp WHERE id=$id",
            ("$status", status), ("$timestamp", Now()), ("$id", id));

    /// <summary>
    /// Makes the given collection the only one for its local calendar day by deleting earlier collections
    /// from that day, together with their responses and failed requests. Collections still 'running' are left alone
    /// because another process may be writing to them.
    /// </summary>
    public void DeleteEarlierCollectionsFromSameDay(string collectionId)
    {
        var startedAtText = GetStartedAt(collectionId);
        var startedAt = DateTimeOffset.Parse(startedAtText);
        var dayStart = new DateTimeOffset(startedAt.LocalDateTime.Date);
        var dayEnd = new DateTimeOffset(startedAt.LocalDateTime.Date.AddDays(1));

        const string earlierCollectionIds = """
            SELECT id FROM collections
            WHERE started_at >= $dayStart AND started_at < $dayEnd
              AND started_at < $startedAt AND status != 'running'
            """;

        // Child tables first, so a failure part-way never leaves rows pointing at a deleted collection.
        Execute($"""
            DELETE FROM raw_responses WHERE collection_id IN ({earlierCollectionIds});
            DELETE FROM failed_requests WHERE collection_id IN ({earlierCollectionIds});
            DELETE FROM collections WHERE id IN ({earlierCollectionIds});
            """,
            ("$dayStart", dayStart.ToUniversalTime().ToString("o")),
            ("$dayEnd", dayEnd.ToUniversalTime().ToString("o")),
            ("$startedAt", startedAtText));
    }

    string GetStartedAt(string collectionId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT started_at FROM collections WHERE id = $id";
        command.Parameters.AddWithValue("$id", collectionId);
        return (string)command.ExecuteScalar()!;
    }

    public void SaveResponse(string collectionId, string endpoint, long? appid, string body) =>
        Execute("""
            INSERT OR IGNORE INTO raw_responses (collection_id, collected_at, endpoint, appid, response)
            VALUES ($collectionId, $timestamp, $endpoint, $appid, $response)
            """,
            ("$collectionId", collectionId), ("$timestamp", Now()), ("$endpoint", endpoint),
            ("$appid", appid), ("$response", body));

    public void SaveFailure(string collectionId, string endpoint, long? appid, int? status, string error, int attempts) =>
        Execute("""
            INSERT INTO failed_requests (collection_id, failed_at, endpoint, appid, http_status, error, attempts)
            VALUES ($collectionId, $timestamp, $endpoint, $appid, $httpStatus, $errorMessage, $attempts)
            """,
            ("$collectionId", collectionId), ("$timestamp", Now()), ("$endpoint", endpoint),
            ("$appid", appid), ("$httpStatus", status), ("$errorMessage", error), ("$attempts", attempts));

    /// <summary>True if a collection that stored data has started at or after <paramref name="since"/>.</summary>
    public bool HasSuccessfulCollectionSince(DateTimeOffset since)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM collections WHERE status IN ('completed','partial') AND started_at >= $since";
        command.Parameters.AddWithValue("$since", since.UtcDateTime.ToString("o").Replace("Z", "+00:00"));
        return (long)command.ExecuteScalar()! > 0;
    }

    public void Dispose() => _connection.Dispose();
}
