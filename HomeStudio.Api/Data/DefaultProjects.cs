using HomeStudio.Api.Data.Entities;
using HomeStudio.Shared.Board;

namespace HomeStudio.Api.Data;

/// <summary>The projects a new user starts with, from the feature spec.</summary>
public static class DefaultProjects
{
    private static readonly (Space Space, string Name, string Colour)[] All =
    [
        (Space.Personal, "Home", "#60A5FA"),
        (Space.Personal, "Family", "#F472B6"),
        (Space.Personal, "Fitness", "#34D399"),
        (Space.Personal, "Fishing", "#38BDF8"),
        (Space.Personal, "Learning", "#A78BFA"),
        (Space.Work, "Loki", "#EF3B3B"),
        (Space.Work, "Heimdall", "#F59E0B"),
        (Space.Work, "Kronos TMS", "#818CF8"),
        (Space.Work, "HomeStudio", "#2DD4BF"),
    ];

    /// <summary>Later family members get no business projects, and no private copy of a shared project (Family, Home) that already exists.</summary>
    public static IEnumerable<Project> For(Guid userId, bool firstUser = true, IReadOnlyCollection<string>? sharedNames = null) =>
        All.Where(p => firstUser || p.Space == Space.Personal)
           .Where(p => !(p.Space == Space.Personal && (sharedNames?.Contains(p.Name) ?? false)))
           .Select((p, i) => new Project
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Space = p.Space,
            Name = p.Name,
            Colour = p.Colour,
            Position = i
        });
}
