using HomeStudio.Api.Data.Entities;
using HomeStudio.Shared.Board;
using HomeStudio.Shared.Wiki;

namespace HomeStudio.Api.Data;

/// <summary>The Work wiki a new user starts with, from the feature spec.</summary>
public static class DefaultWiki
{
    private static readonly (string Title, string? Template, (string Title, string? Template)[] Children)[] Tree =
    [
        ("Loki", WikiTemplates.BusinessPlan, [("Services and pricing", null), ("Website", null), ("Clients", null)]),
        ("Heimdall", WikiTemplates.BusinessPlan, [("Brand", null), ("Channels", null)]),
        ("Kronos TMS", null, [("SaaS plan", WikiTemplates.BusinessPlan)]),
        ("HomeStudio", null, []),
        ("How we work", null, [("Workflow: idea to support", WikiTemplates.Workflow)]),
    ];

    public static IEnumerable<WikiPage> For(Guid userId)
    {
        var now = DateTime.UtcNow;
        var position = 0;
        foreach (var (title, template, children) in Tree)
        {
            var parent = Page(userId, null, title, template, position++, now);
            yield return parent;
            var childPosition = 0;
            foreach (var (childTitle, childTemplate) in children)
            {
                yield return Page(userId, parent.Id, childTitle, childTemplate, childPosition++, now);
            }
        }
    }

    private static WikiPage Page(Guid userId, Guid? parentId, string title, string? template, int position, DateTime now) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Space = Space.Work,
        ParentId = parentId,
        Title = title,
        Template = template,
        Body = WikiTemplates.Body(template),
        Position = position,
        UpdatedAt = now
    };
}
