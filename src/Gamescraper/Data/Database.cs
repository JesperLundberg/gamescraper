using Microsoft.Data.Sqlite;

sealed class Database : IDisposable
{
    readonly SqliteConnection _conn;

    public Database(string path)
    {
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { } dir)
        {
            Directory.CreateDirectory(dir);
        }

        _conn = new SqliteConnection($"Data Source={path}");
        _conn.Open();

        // WAL lets a manual `--once` run share the file with the daemon.
        Exec("PRAGMA journal_mode=WAL; PRAGMA busy_timeout=10000;");
        Exec("""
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

    void Exec(string sql, params (string, object?)[] args)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
        cmd.ExecuteNonQuery();
    }

    /// <summary>Collections left 'running' by a crash or restart are closed so history stays honest.</summary>
    public int MarkStaleRunningAsInterrupted() => ExecCount(
        "UPDATE collections SET status='interrupted', completed_at=$t WHERE status='running'",
        ("$t", Now()));

    int ExecCount(string sql, params (string, object?)[] args)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
        return cmd.ExecuteNonQuery();
    }

    public string StartCollection()
    {
        var id = Guid.NewGuid().ToString();
        Exec("INSERT INTO collections (id, started_at, status) VALUES ($id, $t, 'running')",
            ("$id", id), ("$t", Now()));
        return id;
    }

    public void FinishCollection(string id, string status) =>
        Exec("UPDATE collections SET status=$s, completed_at=$t WHERE id=$id",
            ("$s", status), ("$t", Now()), ("$id", id));

    public void SaveResponse(string collectionId, string endpoint, long? appid, string body) =>
        Exec("""
            INSERT OR IGNORE INTO raw_responses (collection_id, collected_at, endpoint, appid, response)
            VALUES ($c, $t, $e, $a, $r)
            """,
            ("$c", collectionId), ("$t", Now()), ("$e", endpoint), ("$a", appid), ("$r", body));

    public void SaveFailure(string collectionId, string endpoint, long? appid, int? status, string error, int attempts) =>
        Exec("""
            INSERT INTO failed_requests (collection_id, failed_at, endpoint, appid, http_status, error, attempts)
            VALUES ($c, $t, $e, $a, $s, $m, $n)
            """,
            ("$c", collectionId), ("$t", Now()), ("$e", endpoint), ("$a", appid),
            ("$s", status), ("$m", error), ("$n", attempts));

    /// <summary>True if a collection that stored data has started at or after <paramref name="since"/>.</summary>
    public bool HasSuccessfulCollectionSince(DateTimeOffset since)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM collections WHERE status IN ('completed','partial') AND started_at >= $s";
        cmd.Parameters.AddWithValue("$s", since.UtcDateTime.ToString("o").Replace("Z", "+00:00"));
        return (long)cmd.ExecuteScalar()! > 0;
    }

    public void Dispose() => _conn.Dispose();
}
