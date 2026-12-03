sealed class Collector(Database db, SteamClient steam)
{
    // appid-less endpoints. Achievements (one request per game) are added in a later step.
    static readonly (string Endpoint, string Query)[] Requests =
    [
        ("IPlayerService/GetOwnedGames/v1", "&include_appinfo=1&include_played_free_games=1"),
        ("IPlayerService/GetRecentlyPlayedGames/v1", ""),
    ];

    public async Task RunAsync(CancellationToken ct)
    {
        var id = db.StartCollection();
        Log.Info($"Collection {id} started");
        int ok = 0, failed = 0;

        try
        {
            foreach (var (endpoint, query) in Requests)
            {
                var r = await steam.GetAsync(endpoint, query, ct);
                if (r.Ok)
                {
                    db.SaveResponse(id, endpoint, null, r.Body!);
                    ok++;
                }
                else
                {
                    db.SaveFailure(id, endpoint, null, r.HttpStatus, r.Error!, r.Attempts);
                    Log.Info($"Request failed: {endpoint}: {r.Error} after {r.Attempts} attempts");
                    failed++;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown mid-run: leave it 'running'; the next start marks it 'interrupted'.
            throw;
        }

        var status = failed == 0 ? "completed" : ok == 0 ? "failed" : "partial";
        db.FinishCollection(id, status);
        Log.Info($"Collection {id} {status}: {ok} succeeded, {failed} failed");
    }
}

static class Log
{
    public static void Info(string message) =>
        Console.WriteLine($"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} {message}");
}
