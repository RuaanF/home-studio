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

public record ProjectDto(Guid Id, Space Space, string Name, string Colour, int Position);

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
    DateTime? DoneAt);

/// <summary>Quick add: Text may hold #project and !due tokens. Today is the caller's local date.</summary>
public record CreateCardRequest(Space Space, BoardColumn Column, string Text, DateOnly Today);

public record UpdateCardRequest(string Title, string? Notes, DateOnly? DueDate, Guid? ProjectId);

public record MoveCardRequest(BoardColumn Column, decimal Position);

public record CreateProjectRequest(Space Space, string Name, string? Colour);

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
