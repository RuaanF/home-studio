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

    /// <summary>True while the board is being fetched (first load and switching space).</summary>
    public bool Loading { get; private set; }
    public string? Error { get; private set; }

    /// <summary>A short "it worked" line (Card deleted, Project renamed). Clears itself after a few seconds.</summary>
    public string? Notice { get; private set; }
    private int _noticeVersion;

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
        Loading = true;
        Changed?.Invoke();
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
        Loading = false;
        Changed?.Invoke();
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

    /// <summary>Adds a card. With a project filter on, the card goes to that project unless the text says #another.</summary>
    public async Task<bool> AddCardAsync(BoardColumn column, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var filter = ProjectFilter;
        return await Run(async () =>
        {
            var response = await http.PostAsJsonAsync("api/cards", new CreateCardRequest(Space, column, text.Trim(), today, filter));
            await EnsureOk(response);
            var card = await response.Content.ReadFromJsonAsync<CardDto>();
            if (card == null) return;
            Cards.Add(card);
            // The card went somewhere the filter hides: say where, so it doesn't look lost.
            if (filter != null && card.ProjectId != filter)
            {
                Notify(card.ProjectId is { } id && Projects.FirstOrDefault(p => p.Id == id) is { } other
                    ? $"Added to {other.Name}"
                    : "Added with no project");
            }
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
            await EnsureOk(response);
        });
        if (!ok) await LoadAsync();
    }

    public async Task<bool> SaveAsync(Guid cardId, UpdateCardRequest request)
    {
        return await Run(async () =>
        {
            var response = await http.PutAsJsonAsync($"api/cards/{cardId}", request);
            await EnsureOk(response);
            var card = await response.Content.ReadFromJsonAsync<CardDto>();
            if (card != null) Replace(card);
        });
    }

    public async Task<bool> DeleteAsync(Guid cardId)
    {
        return await Run(async () =>
        {
            var response = await http.DeleteAsync($"api/cards/{cardId}");
            await EnsureOk(response);
            Cards.RemoveAll(c => c.Id == cardId);
            Notify("Card deleted");
        });
    }

    public async Task<bool> AddProjectAsync(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        return await Run(async () =>
        {
            var response = await http.PostAsJsonAsync("api/projects", new CreateProjectRequest(Space, name.Trim(), null));
            await EnsureOk(response);
            var project = await response.Content.ReadFromJsonAsync<ProjectDto>();
            if (project != null) Projects.Add(project);
        });
    }

    public async Task<bool> UpdateProjectAsync(Guid projectId, string name, string colour)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        return await Run(async () =>
        {
            var response = await http.PutAsJsonAsync($"api/projects/{projectId}", new UpdateProjectRequest(name.Trim(), colour));
            await EnsureOk(response);
            var project = await response.Content.ReadFromJsonAsync<ProjectDto>();
            if (project == null) return;
            var i = Projects.FindIndex(p => p.Id == project.Id);
            if (i >= 0) Projects[i] = project;
        });
    }

    /// <summary>Removes a project. Its cards stay, with no project.</summary>
    public async Task<bool> RemoveProjectAsync(Guid projectId)
    {
        return await Run(async () =>
        {
            var response = await http.DeleteAsync($"api/projects/{projectId}");
            await EnsureOk(response);
            var name = Projects.FirstOrDefault(p => p.Id == projectId)?.Name ?? "Project";
            Projects.RemoveAll(p => p.Id == projectId);
            for (var i = 0; i < Cards.Count; i++)
            {
                if (Cards[i].ProjectId == projectId) Cards[i] = Cards[i] with { ProjectId = null, AssigneeId = null };
            }
            if (ProjectFilter == projectId) ProjectFilter = null;
            Notify($"{name} removed");
        });
    }

    /// <summary>Shows a short confirmation that clears itself.</summary>
    public void Notify(string text)
    {
        Notice = text;
        var version = ++_noticeVersion;
        Changed?.Invoke();
        _ = Task.Delay(2500).ContinueWith(_ =>
        {
            if (version != _noticeVersion) return;
            Notice = null;
            Changed?.Invoke();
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
            Error = ErrorText(ex);
            return false;
        }
        finally
        {
            Changed?.Invoke();
        }
    }

    /// <summary>The server's own reason (for example "Name must be 1 to 80 characters.") when it gives one.</summary>
    internal static async Task EnsureOk(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        var text = "";
        try { text = (await response.Content.ReadAsStringAsync()).Trim(); } catch (HttpRequestException) { }
        // Short plain-text reasons only; JSON problem details fall back to the status code.
        var reason = text.Length is > 0 and <= 200 && !text.StartsWith('{') ? text.Trim('"') : null;
        throw new HttpRequestException(reason ?? "", null, response.StatusCode);
    }

    internal static string ErrorText(HttpRequestException ex)
    {
        if (ex.StatusCode == null) return "Can't reach the server. Check your connection and try again.";
        if (ex.StatusCode == System.Net.HttpStatusCode.BadRequest && !string.IsNullOrEmpty(ex.Message) && !ex.Message.StartsWith("Response status code"))
            return ex.Message;
        return ex.StatusCode switch
        {
            System.Net.HttpStatusCode.NotFound => "That's gone. Someone may have deleted it; reload to catch up.",
            System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden => "You're signed out. Sign in again and retry.",
            System.Net.HttpStatusCode.TooManyRequests => "Too many changes at once. Wait a moment and retry.",
            _ => $"That didn't save ({(int)ex.StatusCode}). Try again."
        };
    }
}
