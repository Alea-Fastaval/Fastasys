namespace Fastasys.ApiService.Modules.Participants.Domain;

public static class ArrivalSettlement
{
    public static (int Total, int Balance) Settle(int amountPaid, decimal checkInTotal)
    {
        var total = (int)Math.Round(checkInTotal, MidpointRounding.AwayFromZero);
        return (total, total - amountPaid);
    }

    public static string PaymentNoteLine(int balance, DateOnly date) =>
        $"Deltageren har betalt {balance} ved checkin {date:yyyy-MM-dd}";
}
