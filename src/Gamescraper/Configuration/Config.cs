sealed record Config(string ApiKey, string SteamId, string DatabasePath, TimeOnly CollectAt)
{
    public static Config FromEnvironment()
    {
        var collectAtText = Environment.GetEnvironmentVariable("COLLECT_AT")
            is { Length: > 0 } configuredTime
            ? configuredTime
            : "03:00";
        if (!TimeOnly.TryParseExact(collectAtText, "HH:mm", out var collectAt))
        {
            throw new InvalidOperationException(
                "COLLECT_AT must be HH:mm (container local time, see TZ)."
            );
        }

        return new Config(
            Required("STEAM_API_KEY"),
            Required("STEAM_ID"),
            Environment.GetEnvironmentVariable("DB_PATH") is { Length: > 0 } configuredDatabasePath
                ? configuredDatabasePath
                : "/data/gamescraper.sqlite",
            collectAt
        );

        static string Required(string name) =>
            Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
                ? value
                : throw new InvalidOperationException($"Environment variable {name} is required.");
    }
}
