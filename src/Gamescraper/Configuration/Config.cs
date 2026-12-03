sealed record Config(string ApiKey, string SteamId, string DbPath, TimeOnly CollectAt)
{
    public static Config FromEnvironment()
    {
        string Required(string name) =>
            Environment.GetEnvironmentVariable(name) is { Length: > 0 } v
                ? v
                : throw new InvalidOperationException($"Environment variable {name} is required.");

        var at = Environment.GetEnvironmentVariable("COLLECT_AT") is { Length: > 0 } s ? s : "03:00";
        if (!TimeOnly.TryParseExact(at, "HH:mm", out var collectAt))
        {
            throw new InvalidOperationException("COLLECT_AT must be HH:mm (container local time, see TZ).");
        }

        return new Config(
            Required("STEAM_API_KEY"),
            Required("STEAM_ID"),
            Environment.GetEnvironmentVariable("DB_PATH") is { Length: > 0 } p ? p : "/data/gamescraper.sqlite",
            collectAt);
    }
}
