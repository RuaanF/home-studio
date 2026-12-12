using HomeStudio.Shared.Board;

namespace HomeStudio.Api.Data.Entities;

public class WikiPage
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Space Space { get; set; }
    public Guid? ParentId { get; set; }
    public required string Title { get; set; }
    public string Body { get; set; } = "";
    public string? Template { get; set; }
    public int Position { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>A card shown in a wiki page's Linked tasks panel.</summary>
public class CardWikiLink
{
    public Guid CardId { get; set; }
    public Guid WikiPageId { get; set; }
}
