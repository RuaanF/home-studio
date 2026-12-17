using System.Globalization;
using System.Text.Json;
using HomeStudio.Shared.Today;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace HomeStudio.Api.Today;

/// <summary>
/// Weather now and the next three days from Open-Meteo, plus the sea (swell, water temperature, tides)
/// from Open-Meteo's marine API. Both are free with no key. Cached for 30 minutes.
/// </summary>
public class WeatherService(HttpClient http, IMemoryCache cache, IOptions<TodayOptions> options, ILogger<WeatherService> logger)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(2);

    public async Task<WeatherDto?> GetAsync(CancellationToken ct)
    {
        if (cache.TryGetValue("today:weather", out WeatherDto? cached)) return cached;

        var o = options.Value;
        var tz = Uri.EscapeDataString(o.TimeZone);
        var forecastUrl = FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={o.Latitude}&longitude={o.Longitude}")
            + "&current=temperature_2m,weather_code,wind_speed_10m,wind_direction_10m,wind_gusts_10m"
            + "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,sunset"
            + $"&timezone={tz}&forecast_days=4";
        var marineUrl = FormattableString.Invariant($"https://marine-api.open-meteo.com/v1/marine?latitude={o.MarineLatitude}&longitude={o.MarineLongitude}")
            + "&hourly=wave_height,swell_wave_height,swell_wave_period,swell_wave_direction,sea_surface_temperature,sea_level_height_msl"
            + $"&timezone={tz}&forecast_days=2";

        // The two calls run side by side. The sea is a bonus: if it fails, the weather still shows.
        var seaTask = GetSeaAsync(marineUrl, ct);
        WeatherDto? weather = null;
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync(forecastUrl, ct));
            weather = Parse(doc.RootElement, o.Place);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or KeyNotFoundException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Weather lookup failed");
        }

        var sea = await seaTask;
        if (weather != null) weather = weather with { Sea = sea };

        // A failure is cached briefly so a broken source isn't called on every page load.
        cache.Set("today:weather", weather, weather == null ? RetryAfter : Fresh);
        return weather;
    }

    private async Task<SeaDto?> GetSeaAsync(string url, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync(url, ct));
            return ParseSea(doc.RootElement, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            logger.LogWarning(ex, "Sea conditions lookup failed");
            return null;
        }
    }

    public static WeatherDto Parse(JsonElement root, string place)
    {
        var current = root.GetProperty("current");
        var code = current.GetProperty("weather_code").GetInt32();

        var daily = root.GetProperty("daily");
        var dates = daily.GetProperty("time");
        var days = new List<WeatherDay>();
        for (var i = 1; i < dates.GetArrayLength(); i++)
        {
            var dayCode = daily.GetProperty("weather_code")[i].GetInt32();
            var rain = daily.GetProperty("precipitation_probability_max")[i];
            days.Add(new WeatherDay(
                DateOnly.Parse(dates[i].GetString()!, CultureInfo.InvariantCulture),
                dayCode,
                WeatherCodes.Describe(dayCode),
                daily.GetProperty("temperature_2m_max")[i].GetDouble(),
                daily.GetProperty("temperature_2m_min")[i].GetDouble(),
                rain.ValueKind == JsonValueKind.Number ? rain.GetInt32() : null));
        }

        // Today's sunset comes as local time, e.g. "2026-12-17T20:01".
        TimeOnly? sunset = null;
        if (daily.TryGetProperty("sunset", out var sunsets) && sunsets.GetArrayLength() > 0
            && sunsets[0].GetString() is { } s
            && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var sunsetAt))
        {
            sunset = TimeOnly.FromDateTime(sunsetAt);
        }

        return new WeatherDto(
            place,
            current.GetProperty("temperature_2m").GetDouble(),
            code,
            WeatherCodes.Describe(code),
            current.GetProperty("wind_speed_10m").GetDouble(),
            days,
            Number(current, "wind_gusts_10m"),
            Number(current, "wind_direction_10m"),
            sunset);
    }

    /// <summary>Sea conditions for the current hour and the next two tides. Null when the source has nothing for this spot.</summary>
    public static SeaDto? ParseSea(JsonElement root, DateTime utcNow)
    {
        var hourly = root.GetProperty("hourly");
        var times = hourly.GetProperty("time").EnumerateArray()
            .Select(t => DateTime.Parse(t.GetString()!, CultureInfo.InvariantCulture))
            .ToList();
        if (times.Count == 0) return null;

        // Times are local to the requested time zone; utc_offset_seconds says how far that is from UTC.
        var offset = root.TryGetProperty("utc_offset_seconds", out var o) && o.ValueKind == JsonValueKind.Number ? o.GetInt32() : 0;
        var now = utcNow.AddSeconds(offset);
        var hour = Math.Max(0, times.FindLastIndex(t => t <= now));

        double? At(string name) =>
            hourly.TryGetProperty(name, out var values) && hour < values.GetArrayLength() && values[hour].ValueKind == JsonValueKind.Number
                ? values[hour].GetDouble()
                : null;

        var sea = new SeaDto(
            At("wave_height"),
            At("swell_wave_height"),
            At("swell_wave_period"),
            At("swell_wave_direction"),
            At("sea_surface_temperature"),
            hourly.TryGetProperty("sea_level_height_msl", out var levels) ? Tides(times, levels, now) : []);

        var empty = sea.WaveM == null && sea.SwellM == null && sea.WaterC == null && sea.Tides.Count == 0;
        return empty ? null : sea;
    }

    /// <summary>
    /// The next two highs or lows after now, from hourly sea level. Each turning point is placed between
    /// the hours by fitting a curve through it and its neighbours, so times land within minutes of the model.
    /// </summary>
    private static List<TideDto> Tides(List<DateTime> times, JsonElement levels, DateTime now)
    {
        var tides = new List<TideDto>();
        var count = Math.Min(times.Count, levels.GetArrayLength());
        for (var i = 1; i < count - 1 && tides.Count < 2; i++)
        {
            if (levels[i - 1].ValueKind != JsonValueKind.Number
                || levels[i].ValueKind != JsonValueKind.Number
                || levels[i + 1].ValueKind != JsonValueKind.Number) continue;
            double a = levels[i - 1].GetDouble(), b = levels[i].GetDouble(), c = levels[i + 1].GetDouble();

            var high = b > a && b >= c;
            var low = b < a && b <= c;
            if (!high && !low) continue;

            var curve = a - 2 * b + c;
            var shift = curve == 0 ? 0 : Math.Clamp((a - c) / (2 * curve), -0.5, 0.5);
            var at = times[i].AddHours(shift);
            if (at <= now) continue;

            var height = b - (a - c) * shift / 4;
            tides.Add(new TideDto(high, new DateTime(at.Year, at.Month, at.Day, at.Hour, at.Minute, 0), Math.Round(height, 2)));
        }
        return tides;
    }

    private static double? Number(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
}
