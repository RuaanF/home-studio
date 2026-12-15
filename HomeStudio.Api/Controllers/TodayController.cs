using HomeStudio.Api.Auth;
using HomeStudio.Api.Data;
using HomeStudio.Api.Today;
using HomeStudio.Shared.Board;
using HomeStudio.Shared.Today;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HomeStudio.Api.Controllers;

[ApiController]
[Route("api/today")]
[Authorize(Policy = AllowedUser.Policy)]
public class TodayController(AppDbContext db) : ControllerBase
{
    /// <summary>
    /// Cards in Doing, and open cards due on or before today, from both spaces.
    /// Family cards count when they are assigned to you, or unassigned and yours.
    /// The client sends its own date, since the server runs in UTC.
    /// </summary>
    [HttpGet("focus")]
    public async Task<ActionResult<TodayFocus>> Focus([FromQuery] DateOnly today)
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();

        var me = userId.Value;
        var cards = await db.VisibleCards(me)
            .Where(c => c.Column != BoardColumn.Done)
            .Where(c => c.Column == BoardColumn.Doing || (c.DueDate != null && c.DueDate <= today))
            .Where(c => c.AssigneeId == me || (c.AssigneeId == null && c.UserId == me))
            .ToListAsync();

        var doing = cards.Where(c => c.Column == BoardColumn.Doing)
            .OrderBy(c => c.Space).ThenBy(c => c.Position)
            .Select(CardsController.ToDto).ToList();
        var due = cards.Where(c => c.Column != BoardColumn.Doing && c.DueDate <= today)
            .OrderBy(c => c.DueDate).ThenBy(c => c.Space)
            .Select(CardsController.ToDto).ToList();

        var projects = await db.Projects
            .Where(p => p.UserId == userId || p.Shared)
            .Select(p => new ProjectDto(p.Id, p.Space, p.Name, p.Colour, p.Position, p.Shared))
            .ToListAsync();

        return new TodayFocus(doing, due, projects);
    }

    /// <summary>Weather for the configured place. 204 when the source can't be reached.</summary>
    [HttpGet("weather")]
    public async Task<ActionResult<WeatherDto>> Weather([FromServices] WeatherService weather, CancellationToken ct)
    {
        var result = await weather.GetAsync(ct);
        return result == null ? NoContent() : result;
    }

    [HttpGet("fixtures")]
    public Task<List<TeamFixtures>> Fixtures([FromServices] FixturesService fixtures, CancellationToken ct) =>
        fixtures.GetAsync(ct);
}
