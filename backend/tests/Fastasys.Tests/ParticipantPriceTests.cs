using System.Text.Json;
using Fastasys.ApiService.Controllers;

namespace Fastasys.Tests;

// Pins the totals of the Infosys Pris breakdown box (Deltagere::calcSignupTotal / calcRealTotal in
// entities/deltagere.php). The lines behind them are pinned in PriceRulesTests.
public class ParticipantPriceTests
{
    private static readonly ParticipantPriceDto Price = new(
        OriginalPrice: 1000,
        Entry: 400,
        Food: 150.50m,
        Wear: 200,
        SignedUpActivities: 90,
        AssignedActivities: 30,
        Other: 75,
        Alea: 50);

    [Fact]
    public void SignupTotal_CountsTheActivitiesSignedUpFor()
    {
        // calcTotal(true): entry + food + activities from signup wishes + wear + Alea + other
        Assert.Equal(400 + 150.50m + 90 + 200 + 50 + 75, Price.SignupTotal);
    }

    [Fact]
    public void CheckInTotal_CountsTheActivitiesAssigned()
    {
        // calcTotal(false): the same with activities from the participant's seats
        Assert.Equal(400 + 150.50m + 30 + 200 + 50 + 75, Price.CheckInTotal);
    }

    [Fact]
    public void Totals_LeaveTheOriginalPriceOut()
    {
        // "Oprindelig pris fra tilmelding" is shown for comparison only
        var withoutOriginal = Price with { OriginalPrice = null };

        Assert.Equal(Price.SignupTotal, withoutOriginal.SignupTotal);
        Assert.Equal(Price.CheckInTotal, withoutOriginal.CheckInTotal);
    }

    [Fact]
    public void Totals_AreSentToTheFrontend_WithØre()
    {
        var json = JsonSerializer.SerializeToElement(Price, JsonSerializerOptions.Web);

        Assert.Equal(965.50m, json.GetProperty("signupTotal").GetDecimal());
        Assert.Equal(905.50m, json.GetProperty("checkInTotal").GetDecimal());
    }

    [Fact]
    public void OriginalPrice_IsSentAsNull_WithoutAConfirmedSignup()
    {
        var json = JsonSerializer.SerializeToElement(Price with { OriginalPrice = null }, JsonSerializerOptions.Web);

        Assert.Equal(JsonValueKind.Null, json.GetProperty("originalPrice").ValueKind);
    }
}
