using System.Globalization;
using System.Text.Json;
using HomeStudio.Shared.Today;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace HomeStudio.Api.Today;

/// <summary>Current weather and the next three days from Open-Meteo (free, no key), cached for 30 minutes.</summary>
public class WeatherService(HttpClient http, IMemoryCache cache, IOptions<TodayOptions> options, ILogger<WeatherService> logger)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(2);

    public async Task<WeatherDto?> GetAsync(CancellationToken ct)
    {
        if (cache.TryGetValue("today:weather", out WeatherDto? cached)) return cached;

        var o = options.Value;
        var url = FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={o.Latitude}&longitude={o.Longitude}")
            + "&current=temperature_2m,weather_code,wind_speed_10m"
            + "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max"
            + $"&timezone={Uri.EscapeDataString(o.TimeZone)}&forecast_days=4";

        WeatherDto? weather = null;
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync(url, ct));
            weather = Parse(doc.RootElement, o.Place);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or KeyNotFoundException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Weather lookup failed");
        }

        // A failure is cached briefly so a broken source isn't called on every page load.
        cache.Set("today:weather", weather, weather == null ? RetryAfter : Fresh);
        return weather;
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

        return new WeatherDto(
            place,
            current.GetProperty("temperature_2m").GetDouble(),
            code,
            WeatherCodes.Describe(code),
            current.GetProperty("wind_speed_10m").GetDouble(),
            days);
    }
}
