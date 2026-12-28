using Fastasys.ApiService.Modules.Outlets.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController(IAuthService authService, FastasysDbContext db, IOutletMembershipFacts outlets) : ControllerBase
{
    [HttpPost("login")]
    [AllowAnonymous]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<AuthResponseDto>> Login([FromBody] LoginDto dto)
    {
        try
        {
            var response = await authService.LoginAsync(dto);
            return response is null
                ? Unauthorized(new { message = "Invalid username or password" })
                : Ok(response);
        }
        catch (TemporaryPasswordChangeRequiredException)
        {
            return Conflict(new { code = "temporaryPasswordChangeRequired" });
        }
        catch (InvalidNewPasswordException)
        {
            return BadRequest(new { code = "invalidNewPassword" });
        }
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthResponseDto>> RefreshToken([FromBody] RefreshTokenDto dto)
    {
        var response = await authService.RefreshTokenAsync(dto);
        if (response == null)
        {
            return BadRequest(new { message = "Invalid or expired token" });
        }
        return Ok(response);
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordDto dto)
    {
        await authService.ResetPasswordRequestAsync(dto);
        return Ok(new { message = "If the email exists, a password reset link has been sent." });
    }

    [HttpPost("logout")]
    [Authorize]
    public IActionResult Logout()
    {
        // Client side discards JWT token upon logout
        return Ok(new { message = "Logged out successfully" });
    }

    [HttpGet("me")]
    [Authorize]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetCurrentUser(CancellationToken ct)
    {
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        var username = User.Identity?.Name;
        var email = User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;
        var roles = User.FindAll(System.Security.Claims.ClaimTypes.Role).Select(c => c.Value);

        return Ok(
            new
            {
                userId,
                username,
                email,
                roles,
                privileges = await EffectivePrivileges.ForSessionAsync(db, outlets, User, ct),
            }
        );
    }
}
