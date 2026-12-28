using Fastasys.ApiService.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Communications.Notifications;

public record SendEmailDto(string RecipientEmail, string Subject, string Body);

public record SendSmsDto(string PhoneNumber, string Text);

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = RequireActiveAdminFilter.Role)]
[TypeFilter(typeof(RequireActiveAdminFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class NotificationsController(IMockNotificationService notificationService) : ControllerBase
{
    [HttpPost("email")]
    public async Task<IActionResult> SendEmail([FromBody] SendEmailDto dto)
    {
        await notificationService.SendEmailAsync(dto.RecipientEmail, dto.Subject, dto.Body);
        return Ok(new { message = "Email simulation recorded; no message sent", simulated = true });
    }

    [HttpPost("sms")]
    public async Task<IActionResult> SendSms([FromBody] SendSmsDto dto)
    {
        await notificationService.SendSmsAsync(dto.PhoneNumber, dto.Text);
        return Ok(new { message = "SMS simulation recorded; no message sent", simulated = true });
    }

    [HttpGet("emails")]
    public IActionResult GetSentEmails()
    {
        return Ok(notificationService.GetSentEmails());
    }

    [HttpGet("sms")]
    public IActionResult GetSentSms()
    {
        return Ok(notificationService.GetSentSms());
    }
}
