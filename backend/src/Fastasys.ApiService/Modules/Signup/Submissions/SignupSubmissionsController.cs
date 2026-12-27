using Fastasys.ApiService.Modules.Signup.Evaluation;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Signup.Submissions;

// A signup that was sent but never confirmed. Name and Email are read from the signup's own data, so they are what the
// person typed, and empty when the data has none. ParticipantId is the participant who edited their signup; null for
// a new participant. CreatedAt is UTC.
public record SignupSubmissionDto(
    int Id,
    DateTime CreatedAt,
    string Language,
    int? ParticipantId,
    string Name,
    string Email
);

public record DeletedSignupSubmissionsDto(int Deleted);

/// <summary>
/// The signups that were sent but never confirmed (agreed 2026-12-07). The previous system kept every sent signup as a file
/// forever; here they are kept until somebody deletes them on this page. Confirmed signups are participants, so they
/// are left alone.
/// </summary>
[ApiController]
[Route("api/management/signup-submissions")]
[Authorize(Policy = "SignupManagement")]
public class SignupSubmissionsController(FastasysDbContext db, ILogger<SignupSubmissionsController> logger)
    : ControllerBase
{
    // Newest first
    [HttpGet]
    public async Task<ActionResult<List<SignupSubmissionDto>>> GetAll(CancellationToken ct)
    {
        var submissions = await db
            .SignupSubmissions.AsNoTracking()
            .Where(submission => submission.ConfirmedAt == null)
            .OrderByDescending(submission => submission.CreatedAt)
            .ThenByDescending(submission => submission.Id)
            .ToListAsync(ct);
        return Ok(submissions.Select(ToDto).ToList());
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var submission = await db.SignupSubmissions.SingleOrDefaultAsync(
            submission => submission.Id == id && submission.ConfirmedAt == null,
            ct
        );
        if (submission == null)
            return NotFound();

        db.SignupSubmissions.Remove(submission);
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Unconfirmed signup submission {SubmissionId} deleted by user {UserId}",
            id,
            User.FindFirstValue(ClaimTypes.NameIdentifier)
        );
        return NoContent();
    }

    // Every unconfirmed signup
    [HttpDelete]
    public async Task<ActionResult<DeletedSignupSubmissionsDto>> DeleteAll(CancellationToken ct)
    {
        var submissions = await db
            .SignupSubmissions.Where(submission => submission.ConfirmedAt == null)
            .ToListAsync(ct);
        db.SignupSubmissions.RemoveRange(submissions);
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "{Count} unconfirmed signup submissions deleted by user {UserId}",
            submissions.Count,
            User.FindFirstValue(ClaimTypes.NameIdentifier)
        );
        return Ok(new DeletedSignupSubmissionsDto(submissions.Count));
    }

    public static SignupSubmissionDto ToDto(SignupSubmission submission)
    {
        var fields = Fields(submission.Data);
        string Field(string key) => fields.GetValueOrDefault(key, string.Empty);

        return new SignupSubmissionDto(
            submission.Id,
            DateTime.SpecifyKind(submission.CreatedAt, DateTimeKind.Utc),
            submission.Language,
            submission.ParticipantId,
            Participant.DisplayName(Field("fornavn"), Field("efternavn"), Field("nickname")),
            Field("email")
        );
    }

    // The data's {page: {key: value}} as key → trimmed text; the first page with a non-empty value wins, as the pages
    // can be edited and an input may move to another page
    private static Dictionary<string, string> Fields(string data)
    {
        var fields = new Dictionary<string, string>();
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(data);
        }
        catch (System.Text.Json.JsonException)
        {
            return fields;
        }
        if (root is not JsonObject pages)
            return fields;

        foreach (var (_, page) in pages)
        {
            if (page is not JsonObject items)
                continue;
            foreach (var (key, value) in items)
            {
                if (SignupEngine.TextOf(value)?.Trim() is { Length: > 0 } text)
                    fields.TryAdd(key, text);
            }
        }
        return fields;
    }
}
