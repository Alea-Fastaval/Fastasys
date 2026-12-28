using Fastasys.ApiService.Modules.Communications.Notifications;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

public sealed class MockNotificationLoggingTests
{
    [Theory]
    [InlineData("normal-test")]
    [InlineData("test\r\nsynthetic-forged")]
    [InlineData("test\u2028synthetic-forged")]
    public async Task MockDispatchRecordsOnlyStaticLogMessages(string marker)
    {
        var logger = new RecordingLogger<MockNotificationService>();
        var service = new MockNotificationService(logger);
        var recipient = $"{marker}@example.invalid";
        var phone = $"+4500000000{marker}";
        await service.SendEmailAsync(recipient, marker, marker);
        await service.SendSmsAsync(phone, marker);

        Assert.Single(service.GetSentEmails());
        Assert.Single(service.GetSentSms());
        Assert.Equal(
            ["Mock email simulation recorded; no message sent", "Mock SMS simulation recorded; no message sent"],
            logger.Messages
        );
        Assert.DoesNotContain(recipient, logger.StructuredValues);
        Assert.DoesNotContain(phone, logger.StructuredValues);
        Assert.DoesNotContain(marker, logger.StructuredValues);
    }
}
