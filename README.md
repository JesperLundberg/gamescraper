# gamescraper

Collects personal Steam data once a day and stores the raw JSON responses in SQLite. No processing.

## Run

Create `.env` (never commit it):

```
STEAM_API_KEY=...
STEAM_ID=7656119...
```

```
docker compose up -d --build              # daemon, collects daily
docker compose run --rm gamescraper --once   # manual collection
```

| Variable | Default | |
|---|---|---|
| `STEAM_API_KEY` | required | |
| `STEAM_ID` | required | SteamID64 |
| `DB_PATH` | `/data/gamescraper.sqlite` | `./data/gamescraper.sqlite` on the host (bind mount) |
| `COLLECT_AT` | `03:00` | `HH:mm` in `TZ` |

On start, if the latest scheduled slot has no successful collection, one runs immediately.
A collection left `running` by a crash is marked `interrupted`; the next one starts fresh.

## Tables

- `collections` – one row per run. Status: `running`, `completed`, `partial`, `failed`, `interrupted`.
- `raw_responses` – unmodified response bodies, unique per (collection, endpoint, appid).
- `failed_requests` – failures (HTTP status, error, attempts), kept apart from responses.

## Steam API notes

Endpoints currently collected:

- `IPlayerService/GetOwnedGames/v1` (`include_appinfo=1`, `include_played_free_games=1`): library, `playtime_forever`
  (minutes), and `playtime_2weeks` for games played recently.
- `IPlayerService/GetRecentlyPlayedGames/v1`: games played in the last two weeks.

Limitations (to verify against the live API with your key):

- If the profile's "Game details" privacy is not Public, Steam returns HTTP 200 with an empty `{"response":{}}`.
  That is stored as a successful response; it cannot be told apart from an empty library.
- Playtime is only a running total. Per-day playtime must be derived later by diffing daily snapshots,
  which is why daily history matters.
- Achievements (`ISteamUserStats/GetPlayerAchievements/v1?appid=`) need one request per game, fail
  for games without achievements, and are subject to the same privacy settings. Not implemented yet.
- Steam has no documented hard rate limit, but returns 429 when throttled; requests retry with backoff (4 attempts).
