record SteamResult(bool Ok, string? Body, int? HttpStatus, string? Error, int Attempts);

sealed class SteamClient(Config config, HttpClient http, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    const int MaxAttempts = 4;
    readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    public static HttpClient CreateHttpClient() =>
        new() { BaseAddress = new Uri("https://api.steampowered.com/"), Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>
    /// GETs a Steam Web API endpoint, retrying timeouts, 429 and 5xx with backoff.
    /// The API key is part of the URL, so error text is scrubbed before it can reach logs or the database.
    /// </summary>
    public async Task<SteamResult> GetAsync(string endpoint, string extraQuery, CancellationToken ct)
    {
        var url = $"{endpoint}/?key={Uri.EscapeDataString(config.ApiKey)}&steamid={config.SteamId}&format=json{extraQuery}";
        int? status = null;
        string error = "unknown";

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            TimeSpan? retryAfter = null;
            try
            {
                using var resp = await http.GetAsync(url, ct);
                status = (int)resp.StatusCode;
                if (resp.IsSuccessStatusCode)
                {
                    return new SteamResult(true, await resp.Content.ReadAsStringAsync(ct), status, null, attempt);
                }

                error = $"HTTP {status}";
                if (status != 429 && status < 500)
                {
                    return new SteamResult(false, null, status, error, attempt);
                }
                retryAfter = resp.Headers.RetryAfter?.Delta;
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                error = "timeout";
            }
            catch (HttpRequestException e)
            {
                error = e.Message.Replace(config.ApiKey, "***");
            }

            if (attempt < MaxAttempts)
            {
                await _delay(retryAfter ?? TimeSpan.FromSeconds(5 * Math.Pow(3, attempt - 1)), ct);
            }
        }

        return new SteamResult(false, null, status, error, MaxAttempts);
    }
}
