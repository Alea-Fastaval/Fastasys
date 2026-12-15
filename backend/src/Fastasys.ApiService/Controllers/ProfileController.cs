using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Controllers;

public record UserProfileDto(string FirstName, string LastName, [Required, EmailAddress] string Email);

public record ChangePasswordDto([Required] string CurrentPassword, [Required] string NewPassword);

[ApiController]
[Authorize]
[Route("api/profile")]
public class ProfileController(FastasysDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<UserProfileDto>> Get(CancellationToken cancellationToken)
    {
        var user = await GetCurrentUser(cancellationToken);
        if (user is null)
            return Unauthorized();

        return new UserProfileDto(user.FirstName, user.LastName, user.Email);
    }

    [HttpPut]
    public async Task<ActionResult<UserProfileDto>> Update(UserProfileDto profile, CancellationToken cancellationToken)
    {
        var user = await GetCurrentUser(cancellationToken);
        if (user is null)
            return Unauthorized();

        user.FirstName = profile.FirstName.Trim();
        user.LastName = profile.LastName.Trim();
        user.Email = profile.Email.Trim();
        await db.SaveChangesAsync(cancellationToken);

        return new UserProfileDto(user.FirstName, user.LastName, user.Email);
    }

    [HttpPut("password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordDto passwords, CancellationToken cancellationToken)
    {
        var user = await GetCurrentUser(cancellationToken);
        if (user is null)
            return Unauthorized();

        if (Encoding.UTF8.GetByteCount(passwords.NewPassword) > 72)
            return BadRequest(new { code = "newPasswordTooLong" });

        var (isValid, _) = AuthService.VerifyPassword(passwords.CurrentPassword, user.PasswordHash);
        if (!isValid)
            return BadRequest(new { code = "wrongCurrentPassword" });

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(passwords.NewPassword);
        await db.SaveChangesAsync(cancellationToken);

        return NoContent();
    }

    private async Task<User?> GetCurrentUser(CancellationToken cancellationToken)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return null;

        return await db.Users.SingleOrDefaultAsync(user => user.Id == userId && user.IsActive, cancellationToken);
    }
}
