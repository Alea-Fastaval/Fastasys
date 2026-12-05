using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Controllers;

public record SignupSubmissionDto(string Email, string FormDataJson);

[ApiController]
[Route("api/[controller]")]
[AllowAnonymous]
public class SignupController(InfosysDbContext db) : ControllerBase
{
    // The scaffold's GET pages (the old signup_pages table) was removed with that table on 2026-12-05. The signup's
    // public page and config endpoints come with the signup engine.

    [HttpPost("submit")]
    public async Task<IActionResult> Submit([FromBody] SignupSubmissionDto dto)
    {
        var submission = new SignupSubmission
        {
            Email = dto.Email,
            FormDataJson = dto.FormDataJson,
            SubmittedAt = DateTime.UtcNow,
            IsConfirmed = false,
            ConfirmationToken = Guid.NewGuid().ToString("N"),
        };

        db.SignupSubmissions.Add(submission);
        await db.SaveChangesAsync();

        return Ok(
            new
            {
                submissionId = submission.Id,
                token = submission.ConfirmationToken,
                message = "Signup submitted successfully. Confirmation pending.",
            }
        );
    }
}
