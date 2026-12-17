using HomeStudio.Api.Data.Entities;
using HomeStudio.Shared.Board;
using Microsoft.EntityFrameworkCore;

namespace HomeStudio.Api.Data;

/// <summary>
/// Everyone on the AllowedEmails list is family. Each person's boards and wiki are
/// their own, except cards in the shared projects (Family and Home), which everyone sees.
/// </summary>
public static class Family
{
    public const string ProjectName = "Family";
    public const string ProjectColour = "#F472B6";

    /// <summary>A Personal project everyone shares. Key never changes; Name is only where it starts.</summary>
    public record SharedProject(string Key, string Name, string Colour);

    public static readonly SharedProject[] SharedProjects =
    [
        new("family", ProjectName, ProjectColour),
        new("home", "Home", "#60A5FA"),
    ];

    /// <summary>The user's own projects plus the shared ones, not archived.</summary>
    public static IQueryable<Project> VisibleProjects(this AppDbContext db, Guid userId) =>
        db.Projects.Where(p => p.ArchivedAt == null && (p.UserId == userId || p.Shared));

    /// <summary>The user's own cards plus every card in a shared project.</summary>
    public static IQueryable<Card> VisibleCards(this AppDbContext db, Guid userId) =>
        db.Cards.Where(c => c.UserId == userId || (c.Project != null && c.Project.Shared && c.Project.ArchivedAt == null));

    /// <summary>
    /// Makes sure each shared project exists once. The first time, the user's own project
    /// of that name becomes the shared one, so its cards are kept.
    /// </summary>
    public static async Task EnsureSharedProjectsAsync(AppDbContext db, Guid userId, ILogger logger)
    {
        foreach (var shared in SharedProjects)
        {
            if (await db.Projects.AnyAsync(p => p.SharedKey == shared.Key && p.ArchivedAt == null)) continue;

            var own = await db.Projects.FirstOrDefaultAsync(p =>
                p.UserId == userId && p.Space == Space.Personal && p.ArchivedAt == null && !p.Shared && p.Name == shared.Name);
            if (own != null)
            {
                own.Shared = true;
                own.SharedKey = shared.Key;
            }
            else
            {
                var count = await db.Projects.CountAsync(p => p.UserId == userId);
                db.Projects.Add(new Project
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    Space = Space.Personal,
                    Name = shared.Name,
                    Colour = shared.Colour,
                    Position = count,
                    Shared = true,
                    SharedKey = shared.Key
                });
            }
            await db.SaveChangesAsync();
            logger.LogInformation("Shared {Project} project set up by user {UserId}", shared.Name, userId);
        }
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
