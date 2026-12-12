using HomeStudio.Shared.Board;

namespace HomeStudio.Api.Data.Entities;

public class Card
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Space Space { get; set; }
    public Guid? ProjectId { get; set; }
    public Project? Project { get; set; }
    public BoardColumn Column { get; set; }
    public required string Title { get; set; }
    public string? Notes { get; set; }
    public DateOnly? DueDate { get; set; }
    public decimal Position { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime MovedAt { get; set; }
    public DateTime? DoneAt { get; set; }
}
