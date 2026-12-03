sealed class Collector(Database database, SteamClient steam)
{
    // appid-less endpoints. Achievements (one request per game) are added in a later step.
    static readonly (string Endpoint, string Query)[] Requests =
    [
        ("IPlayerService/GetOwnedGames/v1", "&include_appinfo=1&include_played_free_games=1"),
        ("IPlayerService/GetRecentlyPlayedGames/v1", ""),
    ];

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var id = database.StartCollection();
        Log.Info($"Collection {id} started");
        int succeededCount = 0, failedCount = 0;

        try
        {
            foreach (var (endpoint, query) in Requests)
            {
                var result = await steam.GetAsync(endpoint, query, cancellationToken);
                if (result.Ok)
                {
                    database.SaveResponse(id, endpoint, null, result.Body!);
                    succeededCount++;
                }
                else
                {
                    database.SaveFailure(id, endpoint, null, result.HttpStatus, result.Error!, result.Attempts);
                    Log.Info($"Request failed: {endpoint}: {result.Error} after {result.Attempts} attempts");
                    failedCount++;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown mid-run: leave it 'running'; the next start marks it 'interrupted'.
            throw;
        }

        var status = failedCount == 0 ? "completed" : succeededCount == 0 ? "failed" : "partial";
        database.FinishCollection(id, status);

        // The latest run that stored data is the day's single record. A fully failed run must not replace a good one.
        if (status != "failed")
        {
            database.DeleteEarlierCollectionsFromSameDay(id);
        }

        Log.Info($"Collection {id} {status}: {succeededCount} succeeded, {failedCount} failed");
    }
}
