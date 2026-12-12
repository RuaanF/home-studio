using HomeStudio.Api.Data.Entities;
using HomeStudio.Shared.Board;
using Microsoft.EntityFrameworkCore;

namespace HomeStudio.Api.Data;

/// <summary>
/// Everyone on the AllowedEmails list is family. Each person's boards and wiki are
/// their own, except cards in the shared Family project, which everyone sees.
/// </summary>
public static class Family
{
    public const string ProjectName = "Family";
    public const string ProjectColour = "#F472B6";

    /// <summary>The user's own projects plus the shared ones, not archived.</summary>
    public static IQueryable<Project> VisibleProjects(this AppDbContext db, Guid userId) =>
        db.Projects.Where(p => p.ArchivedAt == null && (p.UserId == userId || p.Shared));

    /// <summary>The user's own cards plus every card in a shared project.</summary>
    public static IQueryable<Card> VisibleCards(this AppDbContext db, Guid userId) =>
        db.Cards.Where(c => c.UserId == userId || (c.Project != null && c.Project.Shared && c.Project.ArchivedAt == null));

    /// <summary>
    /// Makes sure there is one shared Family project. The first time, the user's own
    /// Family project becomes the shared one, so its cards are kept.
    /// </summary>
    public static async Task EnsureSharedProjectAsync(AppDbContext db, Guid userId, ILogger logger)
    {
        if (await db.Projects.AnyAsync(p => p.Shared && p.ArchivedAt == null)) return;

        var own = await db.Projects.FirstOrDefaultAsync(p =>
            p.UserId == userId && p.Space == Space.Personal && p.ArchivedAt == null && p.Name == ProjectName);
        if (own != null)
        {
            own.Shared = true;
        }
        else
        {
            var count = await db.Projects.CountAsync(p => p.UserId == userId);
            db.Projects.Add(new Project
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Space = Space.Personal,
                Name = ProjectName,
                Colour = ProjectColour,
                Position = count,
                Shared = true
            });
        }
        await db.SaveChangesAsync();
        logger.LogInformation("Shared Family project set up by user {UserId}", userId);
    }

    /// <summary>The first person to sign in owns the business projects and wiki; family members who join later start without them.</summary>
    public static async Task<bool> IsFirstUserAsync(AppDbContext db, Guid userId)
    {
        var first = await db.Users.OrderBy(u => u.CreatedAt).Select(u => (Guid?)u.Id).FirstOrDefaultAsync();
        return first == userId;
    }

    public static async Task<List<MemberDto>> MembersAsync(AppDbContext db, Guid userId)
    {
        var users = await db.Users.OrderBy(u => u.CreatedAt).Select(u => new { u.Id, u.Username }).ToListAsync();
        return users.Select(u => new MemberDto(u.Id, FirstName(u.Username), u.Id == userId)).ToList();
    }

    private static string FirstName(string name)
    {
        var first = name.Split(' ', '@')[0];
        return first.Length == 0 ? name : first;
    }
}
