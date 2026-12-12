using HomeStudio.Api.Auth;
using HomeStudio.Api.Data;
using HomeStudio.Shared.Board;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HomeStudio.Api.Controllers;

[ApiController]
[Route("api/family")]
[Authorize(Policy = AllowedUser.Policy)]
public class FamilyController(AppDbContext db) : ControllerBase
{
    /// <summary>Everyone who has signed in, for assigning Family cards.</summary>
    [HttpGet("members")]
    public async Task<ActionResult<List<MemberDto>>> Members()
    {
        var userId = await User.GetUserIdAsync(db);
        if (userId == null) return Forbid();
        return await Family.MembersAsync(db, userId.Value);
    }
}
