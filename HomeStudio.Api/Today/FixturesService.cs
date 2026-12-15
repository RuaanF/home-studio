using System.Globalization;
using System.Text.Json;
using HomeStudio.Shared.Today;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace HomeStudio.Api.Today;

/// <summary>
/// Each team's next match and last result from TheSportsDB, cached for 30 minutes.
/// The free key only returns home games, one per call.
/// </summary>
public class FixturesService(HttpClient http, IMemoryCache cache, IOptions<TodayOptions> options, ILogger<FixturesService> logger)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(2);

    public async Task<List<TeamFixtures>> GetAsync(CancellationToken ct)
    {
        var result = new List<TeamFixtures>();
        foreach (var team in options.Value.Teams)
        {
            result.Add(await GetTeamAsync(team, ct));
        }
        return result;
    }

    private async Task<TeamFixtures> GetTeamAsync(TeamOption team, CancellationToken ct)
    {
        var key = $"today:fixtures:{team.Id}";
        if (cache.TryGetValue(key, out TeamFixtures? cached) && cached != null) return cached;

        var baseUrl = $"https://www.thesportsdb.com/api/v1/json/{Uri.EscapeDataString(options.Value.SportsDbKey)}";
        var id = Uri.EscapeDataString(team.Id);
        var next = await FetchAsync($"{baseUrl}/eventsnext.php?id={id}", "events", team.Name, ct);
        var last = await FetchAsync($"{baseUrl}/eventslast.php?id={id}", "results", team.Name, ct);

        var reached = next.Ok && last.Ok;
        var fixtures = new TeamFixtures(team.Name, next.Fixture, last.Fixture, reached);
        cache.Set(key, fixtures, reached ? Fresh : RetryAfter);
        return fixtures;
    }

    private async Task<(bool Ok, FixtureDto? Fixture)> FetchAsync(string url, string listName, string team, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync(url, ct));
            return (true, First(doc.RootElement, listName));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Fixtures lookup failed for {Team}", team);
            return (false, null);
        }
    }

    /// <summary>The first event in "events" or "results". The list is null when there is none.</summary>
    public static FixtureDto? First(JsonElement root, string listName)
    {
        if (!root.TryGetProperty(listName, out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
        {
            return null;
        }

        var e = list[0];
        var date = Text(e, "dateEvent") is { } d && DateOnly.TryParse(d, CultureInfo.InvariantCulture, out var parsedDate)
            ? parsedDate
            : (DateOnly?)null;

        // strTimestamp is UTC without an offset, e.g. 2026-12-20T17:30:00.
        DateTimeOffset? kickoff = null;
        if (Text(e, "strTimestamp") is { } ts
            && DateTime.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc))
        {
            kickoff = new DateTimeOffset(utc, TimeSpan.Zero);
        }

        return new FixtureDto(
            Text(e, "strHomeTeam") ?? "?",
            Text(e, "strAwayTeam") ?? "?",
            Text(e, "strLeague"),
            date,
            kickoff,
            Score(e, "intHomeScore"),
            Score(e, "intAwayScore"),
            Text(e, "strVenue"));
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    private static int? Score(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.GetInt32();
        return v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var n) ? n : null;
    }
}
