using System.Globalization;

namespace Fastasys.ApiService.Modules.Participants.Contracts;

public static class ParticipantBadge
{
    // A scanned badge's id, or else the number typed
    public static int? ParticipantIdOf(string input, int year)
    {
        var fromBarcode = IdFromBarcode(input, year);
        if (fromBarcode is { } barcodeId)
            return barcodeId is > 0 and <= int.MaxValue ? (int)barcodeId : null;

        return int.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out var typed) && typed > 0
            ? typed
            : null;
    }

    // The previous system EANToNumber: a scanned badge is turned back into a participant id. A valid EAN-8 whose first two
    // digits are the current year (two digits) holds the id in its last five digits; a valid EAN-8 from another
    // year gives its first seven digits as a number. A valid EAN-13 gives its first twelve digits as a number.
    // Anything else (wrong length, not digits, wrong check digit) is not a barcode.
    public static long? IdFromBarcode(string? input, int currentTwoDigitYear)
    {
        if (input is null || !input.All(char.IsAsciiDigit)) return null;

        if (input.Length == 13)
        {
            var digits = input[..12];
            return NumberToEan13(digits) == input ? long.Parse(digits) : null;
        }

        if (input.Length == 8)
        {
            var digits = input[..7];
            if (NumberToEan8(digits) != input) return null;
            return int.Parse(digits[..2]) == currentTwoDigitYear % 100
                ? int.Parse(digits[2..])
                : int.Parse(digits);
        }

        return null;
    }

    // The previous system Deltagere::getEan8Number: two-digit year, five-digit id and a check digit
    public static string Ean8ForParticipant(int participantId, int year) =>
        NumberToEan8((year % 100).ToString("00") + participantId.ToString("00000"));

    // The previous system numberToEAN8 for a 7-digit string: weights 3,1,3,1,3,1,3
    private static string NumberToEan8(string sevenDigits)
    {
        var sum = 0;
        for (var i = 0; i < 7; i++)
        {
            var digit = sevenDigits[i] - '0';
            sum += i % 2 == 0 ? 3 * digit : digit;
        }

        return sevenDigits + CheckDigit(sum);
    }

    // The previous system numberToEAN13 for a 12-digit string. Its loop starts at index 1, so the first digit is never counted
    // (index 1, 3, ..., 11 weigh 3, index 2, 4, ..., 10 weigh 1). That is kept so the same codes are accepted.
    private static string NumberToEan13(string twelveDigits)
    {
        var sum = 0;
        for (var i = 1; i < 12; i++)
        {
            var digit = twelveDigits[i] - '0';
            sum += i % 2 == 1 ? 3 * digit : digit;
        }

        return twelveDigits + CheckDigit(sum);
    }

    private static int CheckDigit(int sum)
    {
        var control = 10 - sum % 10;
        return control < 10 ? control : 0;
    }
}
