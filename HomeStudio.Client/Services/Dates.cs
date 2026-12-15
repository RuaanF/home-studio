using System.Globalization;

namespace HomeStudio.Client.Services;

public static class Dates
{
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    /// <summary>Yesterday, Today, Tomorrow, a weekday within the next week, otherwise "Jan 8".</summary>
    public static string Friendly(DateOnly date)
    {
        var days = date.DayNumber - Today.DayNumber;
        return days switch
        {
            -1 => "Yesterday",
            0 => "Today",
            1 => "Tomorrow",
            > 1 and < 7 => date.ToString("ddd", CultureInfo.InvariantCulture),
            _ => date.ToString(date.Year == Today.Year ? "MMM d" : "MMM d yyyy", CultureInfo.InvariantCulture)
        };
    }
}
