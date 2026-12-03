record SteamResult(bool Ok, string? Body, int? HttpStatus, string? Error, int Attempts);

sealed class SteamClient(Config config, HttpClient httpClient, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    const int MaxAttempts = 4;
    readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    public static HttpClient CreateHttpClient() =>
        new() { BaseAddress = new Uri("https://api.steampowered.com/"), Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>
    /// GETs a Steam Web API endpoint, retrying timeouts, 429 and 5xx with backoff.
    /// The API key is part of the URL, so error text is scrubbed before it can reach logs or the database.
    /// </summary>
    public async Task<SteamResult> GetAsync(string endpoint, string extraQuery, CancellationToken cancellationToken)
    {
        var url = $"{endpoint}/?key={Uri.EscapeDataString(config.ApiKey)}&steamid={config.SteamId}&format=json{extraQuery}";
        int? status = null;
        string error = "unknown";

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            TimeSpan? retryAfter = null;
            try
            {
                using var response = await httpClient.GetAsync(url, cancellationToken);
                status = (int)response.StatusCode;
                if (response.IsSuccessStatusCode)
                {
                    return new SteamResult(true, await response.Content.ReadAsStringAsync(cancellationToken), status, null, attempt);
                }

                error = $"HTTP {status}";
                if (status != 429 && status < 500)
                {
                    return new SteamResult(false, null, status, error, attempt);
                }
                retryAfter = response.Headers.RetryAfter?.Delta;
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                error = "timeout";
            }
            catch (HttpRequestException exception)
            {
                error = exception.Message.Replace(config.ApiKey, "***");
            }

            if (attempt < MaxAttempts)
            {
                await _delay(retryAfter ?? TimeSpan.FromSeconds(5 * Math.Pow(3, attempt - 1)), cancellationToken);
            }
        }

        return new SteamResult(false, null, status, error, MaxAttempts);
    }
}
