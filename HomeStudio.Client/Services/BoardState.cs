using System.Net.Http.Json;
using HomeStudio.Shared.Board;
using Microsoft.JSInterop;

namespace HomeStudio.Client.Services;

/// <summary>The current space's projects and cards, shared by the sidebar and the board.</summary>
public class BoardState(HttpClient http, IJSRuntime js)
{
    private const string SpaceKey = "hs.space";

    public Space Space { get; private set; } = Space.Personal;
    public List<ProjectDto> Projects { get; private set; } = [];
    public List<CardDto> Cards { get; private set; } = [];
    public Guid? ProjectFilter { get; private set; }
    public string Search { get; private set; } = "";

    /// <summary>Everyone who can sign in, for assigning Family cards.</summary>
    public List<MemberDto> Members { get; private set; } = [];
    public Guid? MeId => Members.FirstOrDefault(m => m.IsMe)?.Id;

    /// <summary>Hide Family cards that are for someone else.</summary>
    public bool OnlyMine { get; private set; }
    public bool HasShared => Projects.Any(p => p.Shared);
    public bool Loaded { get; private set; }
    public string? Error { get; private set; }

    public event Action? Changed;

    /// <summary>Set by other pages before they send you to the board: open the add box, or open a card.</summary>
    public bool PendingAdd { get; set; }
    public Guid? PendingOpen { get; set; }

    /// <summary>Keyboard shortcuts the board listens to (n, Escape).</summary>
    public event Action<string>? Key;

    public void RaiseKey(string key) => Key?.Invoke(key);

    public async Task InitAsync()
    {
        var saved = await js.InvokeAsync<string?>("localStorage.getItem", SpaceKey);
        if (Enum.TryParse(saved, out Space space))
        {
            Space = space;
        }
        await LoadAsync();
    }

    public async Task SetSpaceAsync(Space space)
    {
        Space = space;
        ProjectFilter = null;
        await js.InvokeVoidAsync("localStorage.setItem", SpaceKey, space.ToString());
        await LoadAsync();
    }

    public void SetFilter(Guid? projectId)
    {
        ProjectFilter = projectId;
        Changed?.Invoke();
    }

    public void SetOnlyMine(bool on)
    {
        OnlyMine = on;
        Changed?.Invoke();
    }

    public MemberDto? AssigneeOf(CardDto card) => Members.FirstOrDefault(m => m.Id == card.AssigneeId);

    public void SetSearch(string text)
    {
        Search = text;
        Changed?.Invoke();
    }

    public async Task LoadAsync()
    {
        await Run(async () =>
        {
            // Projects first: the first call adds the starting projects.
            Projects = await http.GetFromJsonAsync<List<ProjectDto>>($"api/projects?space={Space}") ?? [];
            Cards = await http.GetFromJsonAsync<List<CardDto>>($"api/cards?space={Space}") ?? [];
            if (Members.Count == 0)
            {
                Members = await http.GetFromJsonAsync<List<MemberDto>>("api/family/members") ?? [];
            }
            Loaded = true;
        });
    }

    public IEnumerable<CardDto> Visible => Cards
        .Where(c => ProjectFilter == null || c.ProjectId == ProjectFilter)
        .Where(c => !OnlyMine || MeId == null || c.IsFor(MeId.Value))
        .Where(c => Search.Length == 0
            || c.Title.Contains(Search, StringComparison.OrdinalIgnoreCase)
            || (c.Notes?.Contains(Search, StringComparison.OrdinalIgnoreCase) ?? false));

    public IEnumerable<CardDto> InColumn(BoardColumn column) =>
        Visible.Where(c => c.Column == column).OrderBy(c => c.Position);

    public ProjectDto? ProjectOf(CardDto card) => Projects.FirstOrDefault(p => p.Id == card.ProjectId);

    public async Task<bool> AddCardAsync(BoardColumn column, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var today = DateOnly.FromDateTime(DateTime.Now);
        return await Run(async () =>
        {
            var response = await http.PostAsJsonAsync("api/cards", new CreateCardRequest(Space, column, text.Trim(), today));
            response.EnsureSuccessStatusCode();
            var card = await response.Content.ReadFromJsonAsync<CardDto>();
            if (card != null) Cards.Add(card);
        });
    }

    /// <summary>Moves a card into a column, before another card or to the bottom.</summary>
    public async Task MoveAsync(Guid cardId, BoardColumn column, Guid? beforeCardId)
    {
        var card = Cards.FirstOrDefault(c => c.Id == cardId);
        if (card == null || cardId == beforeCardId) return;

        // Work out the position against the whole column, not just the filtered view.
        var others = Cards.Where(c => c.Column == column && c.Id != cardId).OrderBy(c => c.Position).ToList();
        var index = beforeCardId == null ? -1 : others.FindIndex(c => c.Id == beforeCardId);
        decimal position;
        if (others.Count == 0) position = 0;
        else if (index < 0) position = others[^1].Position + 1;
        else if (index == 0) position = others[0].Position - 1;
        else position = (others[index - 1].Position + others[index].Position) / 2;

        if (card.Column == column && card.Position == position) return;

        // Show the move straight away, then save it.
        var doneAt = column == BoardColumn.Done ? (card.Column == BoardColumn.Done ? card.DoneAt : DateTime.UtcNow) : null;
        var movedAt = card.Column == column ? card.MovedAt : DateTime.UtcNow;
        Replace(card with { Column = column, Position = position, MovedAt = movedAt, DoneAt = doneAt });
        Changed?.Invoke();

        var ok = await Run(async () =>
        {
            var response = await http.PutAsJsonAsync($"api/cards/{cardId}/move", new MoveCardRequest(column, position));
            response.EnsureSuccessStatusCode();
        });
        if (!ok) await LoadAsync();
    }

    public async Task<bool> SaveAsync(Guid cardId, UpdateCardRequest request)
    {
        return await Run(async () =>
        {
            var response = await http.PutAsJsonAsync($"api/cards/{cardId}", request);
            response.EnsureSuccessStatusCode();
            var card = await response.Content.ReadFromJsonAsync<CardDto>();
            if (card != null) Replace(card);
        });
    }

    public async Task<bool> DeleteAsync(Guid cardId)
    {
        return await Run(async () =>
        {
            var response = await http.DeleteAsync($"api/cards/{cardId}");
            response.EnsureSuccessStatusCode();
            Cards.RemoveAll(c => c.Id == cardId);
        });
    }

    public async Task<bool> AddProjectAsync(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        return await Run(async () =>
        {
            var response = await http.PostAsJsonAsync("api/projects", new CreateProjectRequest(Space, name.Trim(), null));
            response.EnsureSuccessStatusCode();
            var project = await response.Content.ReadFromJsonAsync<ProjectDto>();
            if (project != null) Projects.Add(project);
        });
    }

    public void ClearError()
    {
        Error = null;
        Changed?.Invoke();
    }

    private void Replace(CardDto card)
    {
        var i = Cards.FindIndex(c => c.Id == card.Id);
        if (i >= 0) Cards[i] = card;
    }

    // Runs an API call, keeps one short error message for the page, and redraws.
    private async Task<bool> Run(Func<Task> action)
    {
        try
        {
            await action();
            Error = null;
            return true;
        }
        catch (HttpRequestException ex)
        {
            Error = ex.StatusCode == null ? "Can't reach the server." : $"That didn't save ({(int)ex.StatusCode}).";
            return false;
        }
        finally
        {
            Changed?.Invoke();
        }
    }
}
