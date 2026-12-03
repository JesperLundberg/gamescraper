var config = Config.FromEnvironment();
var cancellationTokenSource = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellationTokenSource.Cancel();
};
AppDomain.CurrentDomain.ProcessExit += (_, _) => cancellationTokenSource.Cancel();

using var database = new Database(config.DatabasePath);
var collector = new Collector(database, new SteamClient(config, SteamClient.CreateHttpClient()));

var staleCount = database.MarkStaleRunningAsInterrupted();
if (staleCount > 0)
{
    Log.Info($"Marked {staleCount} unfinished collection(s) as interrupted");
}

// Manual trigger: `--once` collects immediately and exits.
if (args.Contains("--once"))
{
    await collector.RunAsync(cancellationTokenSource.Token);
    return;
}

// Catch up on start: if the most recent scheduled slot has no successful collection, run now.
var lastSlot = Schedule.LastSlot(DateTimeOffset.Now, config.CollectAt);
if (!database.HasSuccessfulCollectionSince(lastSlot))
{
    await SafeRun();
}

while (!cancellationTokenSource.IsCancellationRequested)
{
    var nextSlot = Schedule.LastSlot(DateTimeOffset.Now, config.CollectAt).AddDays(1);
    Log.Info($"Next collection at {nextSlot:yyyy-MM-dd HH:mm}");
    try
    {
        await Task.Delay(nextSlot - DateTimeOffset.Now, cancellationTokenSource.Token);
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
        await collector.RunAsync(cancellationTokenSource.Token);
    }
    catch (OperationCanceledException) { }
    catch (Exception exception)
    {
        Log.Info(
            $"Collection crashed: {exception.GetType().Name}: {exception.Message.Replace(config.ApiKey, "***")}"
        );
    }
}
