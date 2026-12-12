using System.Security.Claims;
using HomeStudio.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace HomeStudio.Api.Auth;

public static class AllowedUser
{
    /// <summary>Authorization policy: a verified Google email that is on the AllowedEmails list.</summary>
    public const string Policy = "AllowedUser";

    public static bool IsAllowed(ClaimsPrincipal principal, IConfiguration config)
    {
        // JwtBearer maps "email" to ClaimTypes.Email by default, so check both names.
        var email = principal.FindFirst("email")?.Value ?? principal.FindFirst(ClaimTypes.Email)?.Value;
        var verified = principal.FindFirst("email_verified")?.Value == "true";
        var allowed = config.GetSection("AllowedEmails").Get<string[]>() ?? [];
        return verified && email != null && allowed.Contains(email, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The signed-in user's id in our database, or null when they haven't been
    /// created yet (the client calls /api/auth/me first, which creates them).
    /// </summary>
    public static async Task<Guid?> GetUserIdAsync(this ClaimsPrincipal principal, AppDbContext db)
    {
        var uid = principal.FindFirst("user_id")?.Value;
        if (uid == null)
        {
            return null;
        }

        var id = await db.Users.Where(u => u.GoogleId == uid).Select(u => (Guid?)u.Id).FirstOrDefaultAsync();
        return id;
    }
}
