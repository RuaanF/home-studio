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
}
