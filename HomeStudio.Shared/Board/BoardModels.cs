namespace HomeStudio.Shared.Board;

public enum Space
{
    Personal = 0,
    Work = 1
}

public enum BoardColumn
{
    Backlog = 0,
    ThisWeek = 1,
    Doing = 2,
    Done = 3
}

/// <summary>Shared projects (the Family project) are seen by everyone who can sign in.</summary>
public record ProjectDto(Guid Id, Space Space, string Name, string Colour, int Position, bool Shared = false);

/// <summary>Someone who can sign in to HomeStudio. Name is their first name.</summary>
public record MemberDto(Guid Id, string Name, bool IsMe);

public record CardDto(
    Guid Id,
    Space Space,
    Guid? ProjectId,
    BoardColumn Column,
    string Title,
    string? Notes,
    DateOnly? DueDate,
    decimal Position,
    DateTime MovedAt,
    DateTime? DoneAt,
    Guid? OwnerId = null,
    Guid? AssigneeId = null)
{
    /// <summary>Assigned to this person, or unassigned and made by them.</summary>
    public bool IsFor(Guid userId) => AssigneeId == userId || (AssigneeId == null && OwnerId == userId);
}

/// <summary>
/// Quick add: Text may hold #project and !due tokens. Today is the caller's local date.
/// ProjectId is where the card goes when the text has no #project token (the board's project filter).
/// </summary>
public record CreateCardRequest(Space Space, BoardColumn Column, string Text, DateOnly Today, Guid? ProjectId = null);

/// <summary>AssigneeId only sticks on cards in a shared project.</summary>
public record UpdateCardRequest(string Title, string? Notes, DateOnly? DueDate, Guid? ProjectId, Guid? AssigneeId = null);

public record MoveCardRequest(BoardColumn Column, decimal Position);

public record CreateProjectRequest(Space Space, string Name, string? Colour);

public record UpdateProjectRequest(string Name, string Colour);

public static class ProjectColours
{
    /// <summary>The colours a project can have. New projects take the next one in turn.</summary>
    public static readonly string[] All =
        ["#60A5FA", "#F472B6", "#34D399", "#38BDF8", "#A78BFA", "#F59E0B", "#818CF8", "#2DD4BF", "#EF3B3B", "#94A3B8"];

    public static bool IsValid(string colour) =>
        colour.Length == 7 && colour[0] == '#' && colour[1..].All(Uri.IsHexDigit);
}

public static class BoardRules
{
    /// <summary>Soft limit shown on the Doing column.</summary>
    public const int DoingLimit = 3;

    /// <summary>Done cards drop off the board this many days after they were finished.</summary>
    public const int DoneArchiveDays = 14;

    /// <summary>A card in Doing for longer than this shows as stuck on the overview.</summary>
    public const int StuckDays = 5;

    public static string Label(this BoardColumn column) => column switch
    {
        BoardColumn.ThisWeek => "This week",
        _ => column.ToString()
    };
}
