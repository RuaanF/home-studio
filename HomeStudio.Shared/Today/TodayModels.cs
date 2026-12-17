using HomeStudio.Shared.Board;

namespace HomeStudio.Shared.Today;

/// <summary>What needs attention today, across Personal and Work.</summary>
public record TodayFocus(List<CardDto> Doing, List<CardDto> Due, List<ProjectDto> Projects);

public record WeatherDay(DateOnly Date, int Code, string Summary, double MaxC, double MinC, int? RainChance);

/// <summary>Weather now and the next days. The extras after Days can be missing when a source has none.</summary>
public record WeatherDto(
    string Place,
    double TempC,
    int Code,
    string Summary,
    double WindKmh,
    List<WeatherDay> Days,
    double? WindGustKmh = null,
    double? WindFromDeg = null,
    TimeOnly? Sunset = null,
    SeaDto? Sea = null);

/// <summary>The sea off the beach right now. Heights in metres, period in seconds, directions are where it comes from.</summary>
public record SeaDto(double? WaveM, double? SwellM, double? SwellPeriodS, double? SwellFromDeg, double? WaterC, List<TideDto> Tides);

/// <summary>A coming high or low tide in local time. Approximate: worked out from a global sea-level model, not a tide table.</summary>
public record TideDto(bool High, DateTime At, double HeightM);

/// <summary>One match. Kickoff is in UTC when the source gives a time.</summary>
public record FixtureDto(string Home, string Away, string? League, DateOnly? Date, DateTimeOffset? Kickoff, int? HomeScore, int? AwayScore, string? Venue);

/// <summary>A team's next match and last result. Either can be missing. Reached is false when the source couldn't be reached.</summary>
public record TeamFixtures(string Team, FixtureDto? Next, FixtureDto? Last, bool Reached);

public static class WeatherCodes
{
    /// <summary>Plain words for the WMO weather codes that Open-Meteo returns.</summary>
    public static string Describe(int code) => code switch
    {
        0 => "Clear",
        1 => "Mostly clear",
        2 => "Partly cloudy",
        3 => "Cloudy",
        45 or 48 => "Fog",
        >= 51 and <= 57 => "Drizzle",
        >= 61 and <= 67 => "Rain",
        >= 71 and <= 77 => "Snow",
        >= 80 and <= 82 => "Showers",
        85 or 86 => "Snow showers",
        >= 95 => "Thunderstorms",
        _ => "Unknown"
    };

    private static readonly string[] Points = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];

    /// <summary>Eight-point compass name for a direction in degrees, e.g. 135 is SE.</summary>
    public static string Compass(double degrees)
    {
        var index = (int)Math.Round(((degrees % 360) + 360) % 360 / 45.0) % 8;
        return Points[index];
    }
}
