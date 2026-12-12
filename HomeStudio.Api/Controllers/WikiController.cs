using HomeStudio.Api.Auth;
using HomeStudio.Api.Data;
using HomeStudio.Api.Data.Entities;
using HomeStudio.Shared.Board;
using HomeStudio.Shared.Wiki;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HomeStudio.Api.Controllers;

[ApiController]
[Route("api/wiki")]
[Authorize(Policy = AllowedUser.Policy)]
public class WikiController(AppDbContext db, ILogger<WikiController> logger) : ControllerBase
{
    /// <summary>The space's page tree, without bodies.</summary>
    [HttpGet]
    public async Task<ActionResult<List<WikiPageSummary>>> List([FromQuery] Space space)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        // First visit: add the starting Work wiki. Family members who join later start with an empty wiki.
        if (!await db.WikiPages.AnyAsync(p => p.UserId == userId) && await Family.IsFirstUserAsync(db, userId.Value))
        {
            db.WikiPages.AddRange(DefaultWiki.For(userId.Value));
            await db.SaveChangesAsync();
            logger.LogInformation("Added starting wiki for user {UserId}", userId);
        }

        return await db.WikiPages
            .Where(p => p.UserId == userId && p.Space == space)
            .OrderBy(p => p.Position).ThenBy(p => p.Title)
            .Select(p => new WikiPageSummary(p.Id, p.Space, p.ParentId, p.Title, p.Position, p.Template, p.UpdatedAt))
            .ToListAsync();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<WikiPageDto>> Get(Guid id)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var page = await db.WikiPages.FirstOrDefaultAsync(p => p.Id == id && p.UserId == userId);
        if (page == null) return NotFound();
        return await ToDto(page);
    }

    [HttpPost]
    public async Task<ActionResult<WikiPageDto>> Create(CreateWikiPageRequest request)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var title = request.Title.Trim();
        if (title.Length == 0 || title.Length > 200) return BadRequest("Title must be 1 to 200 characters.");
        if (request.ParentId != null &&
            !await db.WikiPages.AnyAsync(p => p.Id == request.ParentId && p.UserId == userId && p.Space == request.Space))
        {
            return BadRequest("Unknown parent page.");
        }

        var template = WikiTemplates.Names.Contains(request.Template) ? request.Template : null;
        var siblings = await db.WikiPages.CountAsync(p => p.UserId == userId && p.Space == request.Space && p.ParentId == request.ParentId);
        var page = new WikiPage
        {
            Id = Guid.NewGuid(),
            UserId = userId.Value,
            Space = request.Space,
            ParentId = request.ParentId,
            Title = title,
            Template = template,
            Body = WikiTemplates.Body(template),
            Position = siblings,
            UpdatedAt = DateTime.UtcNow
        };
        db.WikiPages.Add(page);
        await db.SaveChangesAsync();
        return await ToDto(page);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<WikiPageDto>> Update(Guid id, UpdateWikiPageRequest request)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var page = await db.WikiPages.FirstOrDefaultAsync(p => p.Id == id && p.UserId == userId);
        if (page == null) return NotFound();

        var title = request.Title.Trim();
        if (title.Length == 0 || title.Length > 200) return BadRequest("Title must be 1 to 200 characters.");

        if (request.ParentId != page.ParentId && request.ParentId != null)
        {
            var pages = await db.WikiPages
                .Where(p => p.UserId == userId && p.Space == page.Space)
                .Select(p => new { p.Id, p.ParentId })
                .ToDictionaryAsync(p => p.Id, p => p.ParentId);
            if (!pages.ContainsKey(request.ParentId.Value)) return BadRequest("Unknown parent page.");

            // Walk up from the new parent: reaching this page would make a loop.
            for (Guid? at = request.ParentId; at != null; at = pages.GetValueOrDefault(at.Value))
            {
                if (at == page.Id) return BadRequest("A page can't go under itself.");
            }
        }

        page.Title = title;
        page.Body = request.Body;
        page.ParentId = request.ParentId;
        page.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return await ToDto(page);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var page = await db.WikiPages.FirstOrDefaultAsync(p => p.Id == id && p.UserId == userId);
        if (page == null) return NotFound();
        if (await db.WikiPages.AnyAsync(p => p.ParentId == id)) return Conflict("Move or delete its sub-pages first.");

        db.WikiPages.Remove(page);
        await db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Adds a card to This week from the page's quick add, linked to the page.</summary>
    [HttpPost("{id:guid}/cards")]
    public async Task<ActionResult<CardDto>> CreateLinkedCard(Guid id, CreateLinkedCardRequest request)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var page = await db.WikiPages.FirstOrDefaultAsync(p => p.Id == id && p.UserId == userId);
        if (page == null) return NotFound();

        var projects = await db.Projects
            .Where(p => p.UserId == userId && p.Space == page.Space && p.ArchivedAt == null)
            .OrderBy(p => p.Position)
            .Select(p => new ProjectDto(p.Id, p.Space, p.Name, p.Colour, p.Position))
            .ToListAsync();
        var parsed = QuickAdd.Parse(request.Text, projects, request.Today);
        if (parsed.Title.Length == 0 || parsed.Title.Length > 300) return BadRequest("Title must be 1 to 300 characters.");

        var top = await db.Cards
            .Where(c => c.UserId == userId && c.Space == page.Space && c.Column == BoardColumn.ThisWeek)
            .MinAsync(c => (decimal?)c.Position) ?? 1m;
        var now = DateTime.UtcNow;
        var card = new Card
        {
            Id = Guid.NewGuid(),
            UserId = userId.Value,
            Space = page.Space,
            ProjectId = parsed.ProjectId,
            Column = BoardColumn.ThisWeek,
            Title = parsed.Title,
            DueDate = parsed.DueDate,
            Position = top - 1,
            CreatedAt = now,
            MovedAt = now
        };
        db.Cards.Add(card);
        db.CardWikiLinks.Add(new CardWikiLink { CardId = card.Id, WikiPageId = page.Id });
        await db.SaveChangesAsync();
        return new CardDto(card.Id, card.Space, card.ProjectId, card.Column, card.Title, card.Notes, card.DueDate, card.Position, card.MovedAt, card.DoneAt);
    }

    /// <summary>Links an existing card to the page.</summary>
    [HttpPut("{id:guid}/cards/{cardId:guid}")]
    public async Task<IActionResult> Link(Guid id, Guid cardId)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        if (!await db.WikiPages.AnyAsync(p => p.Id == id && p.UserId == userId) ||
            !await db.Cards.AnyAsync(c => c.Id == cardId && c.UserId == userId))
        {
            return NotFound();
        }
        if (!await db.CardWikiLinks.AnyAsync(l => l.CardId == cardId && l.WikiPageId == id))
        {
            db.CardWikiLinks.Add(new CardWikiLink { CardId = cardId, WikiPageId = id });
            await db.SaveChangesAsync();
        }
        return NoContent();
    }

    [HttpDelete("{id:guid}/cards/{cardId:guid}")]
    public async Task<IActionResult> Unlink(Guid id, Guid cardId)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        if (!await db.WikiPages.AnyAsync(p => p.Id == id && p.UserId == userId)) return NotFound();
        await db.CardWikiLinks.Where(l => l.WikiPageId == id && l.CardId == cardId).ExecuteDeleteAsync();
        return NoContent();
    }

    private async Task<WikiPageDto> ToDto(WikiPage page)
    {
        var linked = await db.CardWikiLinks.Where(l => l.WikiPageId == page.Id).Select(l => l.CardId).ToListAsync();
        return new WikiPageDto(page.Id, page.Space, page.ParentId, page.Title, page.Body, page.Template, page.UpdatedAt, linked);
    }
}
