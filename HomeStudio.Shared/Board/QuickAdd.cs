using System.Globalization;
using System.Text.RegularExpressions;

namespace HomeStudio.Shared.Board;

/// <summary>
/// Reads a quick-add line such as "Pay municipal account #home !fri".
/// #word picks the project whose name (spaces removed) starts with word.
/// !word sets the due date: today, tomorrow, a weekday (mon or monday),
/// a day and month (25/12) or an ISO date (2027-01-08).
/// @word assigns the card to the family member whose first name starts with word.
/// Tokens that don't match anything stay in the title.
/// </summary>
public static partial class QuickAdd
{
    public record Result(string Title, Guid? ProjectId, DateOnly? DueDate, Guid? AssigneeId = null);

    public static Result Parse(string text, IEnumerable<ProjectDto> projects, DateOnly today, IEnumerable<MemberDto>? members = null)
    {
        Guid? projectId = null;
        DateOnly? due = null;
        Guid? assigneeId = null;
        var memberList = members?.ToList() ?? [];
        var kept = new List<string>();
        var projectList = projects.ToList();

        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (projectId == null && word.Length > 1 && word[0] == '#')
            {
                var match = MatchProject(word[1..], projectList);
                if (match != null)
                {
                    projectId = match.Id;
                    continue;
                }
            }

            if (due == null && word.Length > 1 && word[0] == '!')
            {
                var date = ParseDate(word[1..], today);
                if (date != null)
                {
                    due = date;
                    continue;
                }
            }

            if (assigneeId == null && word.Length > 1 && word[0] == '@')
            {
                var key = word[1..].ToLowerInvariant();
                var member = key == "me"
                    ? memberList.FirstOrDefault(m => m.IsMe)
                    : memberList.FirstOrDefault(m => m.Name.ToLowerInvariant() == key)
                      ?? memberList.FirstOrDefault(m => m.Name.ToLowerInvariant().StartsWith(key));
                if (member != null)
                {
                    assigneeId = member.Id;
                    continue;
                }
            }

            kept.Add(word);
        }

        return new Result(string.Join(' ', kept), projectId, due, assigneeId);
    }

    private static ProjectDto? MatchProject(string token, List<ProjectDto> projects)
    {
        var key = token.ToLowerInvariant();
        static string Squash(string name) => name.Replace(" ", "").ToLowerInvariant();

        return projects.FirstOrDefault(p => Squash(p.Name) == key)
            ?? projects.FirstOrDefault(p => Squash(p.Name).StartsWith(key));
    }

    public static DateOnly? ParseDate(string token, DateOnly today)
    {
        var t = token.ToLowerInvariant();
        switch (t)
        {
            case "today":
            case "tod":
                return today;
            case "tomorrow":
            case "tom":
            case "tmr":
                return today.AddDays(1);
        }

        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
        {
            var name = day.ToString().ToLowerInvariant();
            if (t == name || (t.Length >= 3 && name.StartsWith(t)))
            {
                // Next time that weekday comes round, counting today.
                var ahead = ((int)day - (int)today.DayOfWeek + 7) % 7;
                return today.AddDays(ahead);
            }
        }

        if (DateOnly.TryParseExact(t, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso))
        {
            return iso;
        }

        var dm = DayMonth().Match(t);
        if (dm.Success)
        {
            var dayNum = int.Parse(dm.Groups[1].Value);
            var month = int.Parse(dm.Groups[2].Value);
            if (month is >= 1 and <= 12 && dayNum >= 1 && dayNum <= DateTime.DaysInMonth(today.Year, month))
            {
                var date = new DateOnly(today.Year, month, dayNum);
                // A day that has already passed this year means next year.
                return date < today && dayNum <= DateTime.DaysInMonth(today.Year + 1, month)
                    ? new DateOnly(today.Year + 1, month, dayNum)
                    : date;
            }
        }

        return null;
    }

    [GeneratedRegex(@"^(\d{1,2})/(\d{1,2})$")]
    private static partial Regex DayMonth();
}
