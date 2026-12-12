using System.Security.Claims;
using HomeStudio.Api.Data;
using HomeStudio.Api.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;

namespace HomeStudio.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
 private readonly AppDbContext _db;
 private readonly ILogger<AuthController> _logger;
 private readonly IConfiguration _config;

 public AuthController(AppDbContext db, ILogger<AuthController> logger, IConfiguration config)
 {
     _db = db;
     _logger = logger;
     _config = config;
 }

 [HttpGet("me")]
 [Authorize]
 public async Task<IActionResult> Me()
    {
        var uid = User.FindFirst("user_id")?.Value;
        
	if (uid == null)
        {
            return Unauthorized();
        }
	
	// JwtBearer maps "email" to ClaimTypes.Email by default, so check both names.
	var email = User.FindFirst("email")?.Value ?? User.FindFirst(ClaimTypes.Email)?.Value;
	// Firebase sends this claim as "email_verified".
	var verified = User.FindFirst("email_verified")?.Value == "true";
	var allowed = _config.GetSection("AllowedEmails").Get<string[]>() ?? [];

	if (!verified || email == null || !allowed.Contains(email,StringComparer.OrdinalIgnoreCase))
	{
	    _logger.LogWarning("Denied Login for {Email}", email);
	    return StatusCode(403);
	}

        var user = await _db.Users.FirstOrDefaultAsync(u => u.GoogleId == uid);
        if (user == null)
        {
            // First sign-in for an allowed account: create the user from the token.
            user = new User
            {
                Id = Guid.NewGuid(),
                GoogleId = uid,
                Email = email,
                Username = User.FindFirst("name")?.Value ?? User.FindFirst(ClaimTypes.Name)?.Value ?? email,
                Role = Role.User, // the enum's default value is Admin, so set it explicitly
                CreatedAt = DateTime.UtcNow
            };
            _db.Users.Add(user);
            await _db.SaveChangesAsync();
            _logger.LogInformation("Created user {UserId} on first sign-in", user.Id);
        }
        return Ok(user);      
    }
    
}
