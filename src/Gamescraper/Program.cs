var config = Config.FromEnvironment();
var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};
AppDomain.CurrentDomain.ProcessExit += (_, _) => cts.Cancel();

using var db = new Database(config.DbPath);
var collector = new Collector(db, new SteamClient(config, SteamClient.CreateHttpClient()));

var stale = db.MarkStaleRunningAsInterrupted();
if (stale > 0)
{
    Log.Info($"Marked {stale} unfinished collection(s) as interrupted");
}

// Manual trigger: `--once` collects immediately and exits.
if (args.Contains("--once"))
{
    await collector.RunAsync(cts.Token);
    return;
}

// Catch up on start: if the most recent scheduled slot has no successful collection, run now.
var lastSlot = Schedule.LastSlot(DateTimeOffset.Now, config.CollectAt);
if (!db.HasSuccessfulCollectionSince(lastSlot))
{
    await SafeRun();
}

while (!cts.IsCancellationRequested)
{
    var next = Schedule.LastSlot(DateTimeOffset.Now, config.CollectAt).AddDays(1);
    Log.Info($"Next collection at {next:yyyy-MM-dd HH:mm}");
    try
    {
        await Task.Delay(next - DateTimeOffset.Now, cts.Token);
    }
    catch (OperationCanceledException)
    {
        break;
    }
    await SafeRun();
}

async Task SafeRun()
{
    try
    {
        await collector.RunAsync(cts.Token);
    }
    catch (OperationCanceledException) { }
    catch (Exception e)
    {
        Log.Info(
            $"Collection crashed: {e.GetType().Name}: {e.Message.Replace(config.ApiKey, "***")}"
        );
    }
}
