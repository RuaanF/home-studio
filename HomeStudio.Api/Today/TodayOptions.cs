namespace HomeStudio.Api.Today;

/// <summary>The Today page's place and teams, from the "Today" section of appsettings.</summary>
public class TodayOptions
{
    public string Place { get; set; } = "Melkbosstrand";
    public double Latitude { get; set; } = -33.73111;
    public double Longitude { get; set; } = 18.44194;
    public string TimeZone { get; set; } = "Africa/Johannesburg";

    /// <summary>TheSportsDB key. "123" is the free key: home games only, one result per call.</summary>
    public string SportsDbKey { get; set; } = "123";
    public List<TeamOption> Teams { get; set; } = [];
}

public class TeamOption
{
    public string Name { get; set; } = "";
    public string Id { get; set; } = "";
}
