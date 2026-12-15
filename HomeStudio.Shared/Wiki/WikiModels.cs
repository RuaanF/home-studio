using HomeStudio.Shared.Board;

namespace HomeStudio.Shared.Wiki;

/// <summary>A page in the tree, without its body.</summary>
public record WikiPageSummary(Guid Id, Space Space, Guid? ParentId, string Title, int Position, string? Template, DateTime UpdatedAt);

public record WikiPageDto(
    Guid Id,
    Space Space,
    Guid? ParentId,
    string Title,
    string Body,
    string? Template,
    DateTime UpdatedAt,
    List<Guid> LinkedCardIds);

public record CreateWikiPageRequest(Space Space, Guid? ParentId, string Title, string? Template);

public record UpdateWikiPageRequest(string Title, string Body, Guid? ParentId);

/// <summary>Quick add from a page: same #project !due tokens as the board. The card goes to This week, linked to the page.</summary>
public record CreateLinkedCardRequest(string Text, DateOnly Today);

public static class WikiTemplates
{
    public const string BusinessPlan = "Business plan";
    public const string DecisionRecord = "Decision record";
    public const string HowTo = "How-to";
    public const string Workflow = "Workflow";

    public static readonly string[] Names = [BusinessPlan, DecisionRecord, HowTo, Workflow];

    public static string Body(string? template) => template switch
    {
        BusinessPlan => """
            ## What it sells

            - 

            ## Who it's for

            - 

            ## How it makes money

            - 

            ## Next steps

            - [ ] 

            ## Open questions

            - [ ] 
            """,
        DecisionRecord => """
            ## Decision

            

            ## Why

            - 

            ## Options we didn't take

            - 

            ## Date and owner

            
            """,
        HowTo => """
            ## When to use this

            

            ## Steps

            1. 
            2. 
            3. 

            ## Gotchas

            - 
            """,
        Workflow => """
            ## Stages

            1. **Idea:** 
            2. **Design:** 
            3. **Build:** 
            4. **Test:** 
            5. **Ship:** 
            6. **Support:** 

            ## Definition of done for each stage

            - 
            """,
        _ => ""
    };
}
