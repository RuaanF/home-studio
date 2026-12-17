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
    [HttpGet]
    public async Task<ActionResult<List<ProjectDto>>> List([FromQuery] Space space)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        // First visit: give the user the starting projects for both spaces.
        if (!await db.Projects.AnyAsync(p => p.UserId == userId))
        {
            var firstUser = await Family.IsFirstUserAsync(db, userId.Value);
            // Shared projects that already exist (by their built-in name) aren't added again as private ones.
            var existingKeys = await db.Projects.Where(p => p.SharedKey != null && p.ArchivedAt == null).Select(p => p.SharedKey!).ToListAsync();
            var sharedNames = Family.SharedProjects.Where(s => existingKeys.Contains(s.Key)).Select(s => s.Name).ToList();
            db.Projects.AddRange(DefaultProjects.For(userId.Value, firstUser, sharedNames));
            await db.SaveChangesAsync();
            logger.LogInformation("Added starting projects for user {UserId}", userId);
        }
        await Family.EnsureSharedProjectsAsync(db, userId.Value, logger);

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

        if (request.Colour != null && !ProjectColours.IsValid(request.Colour)) return BadRequest("Colour must look like #60A5FA.");

        var count = await db.Projects.CountAsync(p => p.UserId == userId);
        var project = new Project
        {
            Id = Guid.NewGuid(),
            UserId = userId.Value,
            Space = request.Space,
            Name = name,
            Colour = string.IsNullOrWhiteSpace(request.Colour) ? ProjectColours.All[count % ProjectColours.All.Length] : request.Colour,
            Position = count
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync();

        return new ProjectDto(project.Id, project.Space, project.Name, project.Colour, project.Position, project.Shared);
    }

    /// <summary>Renames or recolours a project. The owner can edit their own; anyone can edit a shared one.</summary>
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ProjectDto>> Update(Guid id, UpdateProjectRequest request)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var name = request.Name.Trim();
        if (name.Length == 0 || name.Length > 80) return BadRequest("Name must be 1 to 80 characters.");
        if (!ProjectColours.IsValid(request.Colour)) return BadRequest("Colour must look like #60A5FA.");

        var project = await db.VisibleProjects(userId.Value).FirstOrDefaultAsync(p => p.Id == id);
        if (project == null) return NotFound();

        project.Name = name;
        project.Colour = request.Colour;
        await db.SaveChangesAsync();
        return new ProjectDto(project.Id, project.Space, project.Name, project.Colour, project.Position, project.Shared);
    }

    /// <summary>
    /// Removes (archives) the project. Its cards stay on the board with no project, so nothing is lost.
    /// Only the owner can remove a project, and shared projects (Family, Home) can't be removed,
    /// because everyone's cards live in them.
    /// </summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Archive(Guid id)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id && p.UserId == userId && p.ArchivedAt == null);
        if (project == null) return NotFound();
        if (project.Shared) return BadRequest($"{project.Name} is shared with everyone, so it can't be removed.");

        await using var transaction = await db.Database.BeginTransactionAsync();
        var moved = await db.Cards.Where(c => c.ProjectId == id).ExecuteUpdateAsync(c => c.SetProperty(x => x.ProjectId, (Guid?)null));
        project.ArchivedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        logger.LogInformation("Project {ProjectId} removed by user {UserId}; {Cards} cards now have no project", id, userId, moved);
        return NoContent();
    }
}
