using HomeStudio.Api.Auth;
using HomeStudio.Api.Data;
using HomeStudio.Api.Data.Entities;
using HomeStudio.Shared.Board;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HomeStudio.Api.Controllers;

[ApiController]
[Route("api/projects")]
[Authorize(Policy = AllowedUser.Policy)]
public class ProjectsController(AppDbContext db, ILogger<ProjectsController> logger) : ControllerBase
{
    private static readonly string[] Palette =
        ["#60A5FA", "#F472B6", "#34D399", "#38BDF8", "#A78BFA", "#F59E0B", "#818CF8", "#2DD4BF", "#94A3B8"];

    [HttpGet]
    public async Task<ActionResult<List<ProjectDto>>> List([FromQuery] Space space)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        // First visit: give the user the starting projects for both spaces.
        if (!await db.Projects.AnyAsync(p => p.UserId == userId))
        {
            var firstUser = await Family.IsFirstUserAsync(db, userId.Value);
            var sharedExists = await db.Projects.AnyAsync(p => p.Shared && p.ArchivedAt == null);
            db.Projects.AddRange(DefaultProjects.For(userId.Value, firstUser, sharedExists));
            await db.SaveChangesAsync();
            logger.LogInformation("Added starting projects for user {UserId}", userId);
        }
        await Family.EnsureSharedProjectAsync(db, userId.Value, logger);

        return await db.VisibleProjects(userId.Value)
            .Where(p => p.Space == space)
            .OrderBy(p => p.Position)
            .Select(p => new ProjectDto(p.Id, p.Space, p.Name, p.Colour, p.Position, p.Shared))
            .ToListAsync();
    }

    [HttpPost]
    public async Task<ActionResult<ProjectDto>> Create(CreateProjectRequest request)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var name = request.Name.Trim();
        if (name.Length == 0 || name.Length > 80) return BadRequest("Name must be 1 to 80 characters.");

        var count = await db.Projects.CountAsync(p => p.UserId == userId);
        var project = new Project
        {
            Id = Guid.NewGuid(),
            UserId = userId.Value,
            Space = request.Space,
            Name = name,
            Colour = string.IsNullOrWhiteSpace(request.Colour) ? Palette[count % Palette.Length] : request.Colour,
            Position = count
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync();

        return new ProjectDto(project.Id, project.Space, project.Name, project.Colour, project.Position, project.Shared);
    }

    /// <summary>Archives the project. Its cards stay, still linked to it. Only its owner can archive it.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Archive(Guid id)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id && p.UserId == userId);
        if (project == null) return NotFound();

        project.ArchivedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return NoContent();
    }
}
