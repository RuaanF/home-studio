using HomeStudio.Shared.Board;

namespace HomeStudio.Api.Data.Entities;

public class Project
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Space Space { get; set; }
    public required string Name { get; set; }
    public required string Colour { get; set; }
    public int Position { get; set; }
    public DateTime? ArchivedAt { get; set; }

    /// <summary>Seen and edited by everyone who can sign in (the Family project).</summary>
    public bool Shared { get; set; }
}
