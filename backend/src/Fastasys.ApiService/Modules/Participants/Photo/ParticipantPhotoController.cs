using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Participants.Photo;

[ApiController]
[Route("api/participants/{participantId:int}/photo")]
[Authorize(Policy = "ParticipantManagement")]
public class ParticipantPhotoController(IParticipantPhotoOperations photos, ILogger<ParticipantPhotoController> logger) : ControllerBase
{
    [HttpGet("cropped")]
    public Task<IActionResult> GetCropped(int participantId) => Read(participantId, true);

    [HttpGet("original")]
    public Task<IActionResult> GetOriginal(int participantId) => Read(participantId, false);

    [HttpPut]
    [RequestSizeLimit(32 * 1024 * 1024)]
    public async Task<IActionResult> Update(int participantId, [FromBody] UpdateParticipantPhotoDto dto)
    {
        var result = await photos.UpdateAsync(participantId, dto);
        if (result == ParticipantPhotoStatus.Invalid)
            return BadRequest(new { message = "The photo must be a PNG, JPEG or GIF image of at most 10 MB" });
        if (result == ParticipantPhotoStatus.NotFound)
            return NotFound(new { message = "Participant not found" });
        logger.LogInformation("Participant {ParticipantId}'s photo uploaded by user {UserId}", participantId, User?.FindFirstValue(ClaimTypes.NameIdentifier));
        return NoContent();
    }

    private async Task<IActionResult> Read(int participantId, bool cropped)
    {
        var photo = await photos.ReadAsync(participantId, cropped);
        return photo == null ? NotFound(new { message = "No photo" }) : File(photo.Bytes, photo.ContentType);
    }
}
