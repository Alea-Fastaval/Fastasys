using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Communications.Notifications;

public record SendEmailDto(string RecipientEmail, string Subject, string Body);

public record SendSmsDto(string PhoneNumber, string Text);

[ApiController]
[Route("api/[controller]")]
public class NotificationsController(IMockNotificationService notificationService) : ControllerBase
{
    [HttpPost("email")]
    [Authorize]
    public async Task<IActionResult> SendEmail([FromBody] SendEmailDto dto)
    {
        await notificationService.SendEmailAsync(dto.RecipientEmail, dto.Subject, dto.Body);
        return Ok(new { message = "Email dispatched via Mock Notification Service" });
    }

    [HttpPost("sms")]
    [Authorize]
    public async Task<IActionResult> SendSms([FromBody] SendSmsDto dto)
    {
        await notificationService.SendSmsAsync(dto.PhoneNumber, dto.Text);
        return Ok(new { message = "SMS dispatched via Mock Notification Service" });
    }

    [HttpGet("emails")]
    [Authorize]
    public IActionResult GetSentEmails()
    {
        return Ok(notificationService.GetSentEmails());
    }

    [HttpGet("sms")]
    [Authorize]
    public IActionResult GetSentSms()
    {
        return Ok(notificationService.GetSentSms());
    }
}
