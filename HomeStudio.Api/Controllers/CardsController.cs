using HomeStudio.Api.Auth;
using HomeStudio.Api.Data;
using HomeStudio.Api.Data.Entities;
using HomeStudio.Shared.Board;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HomeStudio.Api.Controllers;

[ApiController]
[Route("api/cards")]
[Authorize(Policy = AllowedUser.Policy)]
public class CardsController(AppDbContext db) : ControllerBase
{
    /// <summary>The space's board. Done cards drop off after BoardRules.DoneArchiveDays.</summary>
    [HttpGet]
    public async Task<ActionResult<List<CardDto>>> List([FromQuery] Space space)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var archiveBefore = DateTime.UtcNow.AddDays(-BoardRules.DoneArchiveDays);
        return await db.Cards
            .Where(c => c.UserId == userId && c.Space == space)
            .Where(c => c.Column != BoardColumn.Done || c.DoneAt >= archiveBefore)
            .OrderBy(c => c.Position)
            .Select(c => ToDto(c))
            .ToListAsync();
    }

    /// <summary>Quick add: the text may carry #project and !due tokens. New cards go to the top.</summary>
    [HttpPost]
    public async Task<ActionResult<CardDto>> Create(CreateCardRequest request)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var projects = await db.Projects
            .Where(p => p.UserId == userId && p.Space == request.Space && p.ArchivedAt == null)
            .OrderBy(p => p.Position)
            .Select(p => new ProjectDto(p.Id, p.Space, p.Name, p.Colour, p.Position))
            .ToListAsync();

        var parsed = QuickAdd.Parse(request.Text, projects, request.Today);
        if (parsed.Title.Length == 0 || parsed.Title.Length > 300) return BadRequest("Title must be 1 to 300 characters.");

        var top = await db.Cards
            .Where(c => c.UserId == userId && c.Space == request.Space && c.Column == request.Column)
            .MinAsync(c => (decimal?)c.Position) ?? 1m;

        var now = DateTime.UtcNow;
        var card = new Card
        {
            Id = Guid.NewGuid(),
            UserId = userId.Value,
            Space = request.Space,
            ProjectId = parsed.ProjectId,
            Column = request.Column,
            Title = parsed.Title,
            DueDate = parsed.DueDate,
            Position = top - 1,
            CreatedAt = now,
            MovedAt = now,
            DoneAt = request.Column == BoardColumn.Done ? now : null
        };
        db.Cards.Add(card);
        await db.SaveChangesAsync();
        return ToDto(card);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<CardDto>> Update(Guid id, UpdateCardRequest request)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var card = await db.Cards.FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId);
        if (card == null) return NotFound();

        var title = request.Title.Trim();
        if (title.Length == 0 || title.Length > 300) return BadRequest("Title must be 1 to 300 characters.");
        if (request.ProjectId != null &&
            !await db.Projects.AnyAsync(p => p.Id == request.ProjectId && p.UserId == userId))
        {
            return BadRequest("Unknown project.");
        }

        card.Title = title;
        card.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes;
        card.DueDate = request.DueDate;
        card.ProjectId = request.ProjectId;
        await db.SaveChangesAsync();
        return ToDto(card);
    }

    /// <summary>Drag and drop: the client sends the target column and a position between the neighbours.</summary>
    [HttpPut("{id:guid}/move")]
    public async Task<ActionResult<CardDto>> Move(Guid id, MoveCardRequest request)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var card = await db.Cards.FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId);
        if (card == null) return NotFound();

        var now = DateTime.UtcNow;
        if (card.Column != request.Column)
        {
            card.MovedAt = now;
            card.DoneAt = request.Column == BoardColumn.Done ? now : null;
        }
        card.Column = request.Column;
        card.Position = request.Position;
        await db.SaveChangesAsync();
        return ToDto(card);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var deleted = await db.Cards.Where(c => c.Id == id && c.UserId == userId).ExecuteDeleteAsync();
        return deleted == 0 ? NotFound() : NoContent();
    }

    internal static CardDto ToDto(Card c) =>
        new(c.Id, c.Space, c.ProjectId, c.Column, c.Title, c.Notes, c.DueDate, c.Position, c.MovedAt, c.DoneAt);
}
