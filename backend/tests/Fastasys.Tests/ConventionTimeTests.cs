using Fastasys.ApiService.Conventions;
using System.Globalization;

namespace Fastasys.Tests;

public sealed class ConventionTimeTests
{
    [Theory]
    [InlineData("2026-12-31T23:15:00Z", "2027-01-01")]
    [InlineData("2027-03-28T22:15:00Z", "2027-03-29")] // Summer time
    [InlineData("2027-10-31T22:15:00Z", "2027-10-31")] // Winter time again
    [InlineData("2027-01-01T00:15:00+02:00", "2026-12-31")]
    public void DatesUseCopenhagenAndRecognizeStoredUtc(string input, string expected)
    {
        var instant = DateTimeOffset.Parse(input, CultureInfo.InvariantCulture);
        var date = DateOnly.Parse(expected, CultureInfo.InvariantCulture);
        Assert.Equal(date, ConventionTime.DateAt(instant));
        Assert.Equal(date, ConventionTime.DateFromUtc(instant.UtcDateTime));
        Assert.Equal(date, ConventionTime.DateFromStoredUtc(DateTime.SpecifyKind(instant.UtcDateTime, DateTimeKind.Unspecified)));
    }

    [Theory]
    [InlineData("2027-02-01T00:00", "2027-01-31T23:00:00Z")] // winter time, UTC+1
    [InlineData("2027-03-29T10:00", "2027-03-29T08:00:00Z")] // summer time, UTC+2
    [InlineData("2027-03-28T01:59", "2027-03-28T00:59:00Z")] // just before the clocks go forward
    [InlineData("2027-03-28T02:30", "2027-03-28T01:30:00Z")] // the skipped hour is read an hour later: 03:30
    [InlineData("2027-10-31T02:30", "2027-10-31T01:30:00Z")] // a time that exists twice is read as winter time
    [InlineData("2027-03-28T02:30:45", "2027-03-28T01:30:45Z")] // Preserve seconds
    public void CopenhagenToUtc_ReadsDanishWallClockTime(string wallClock, string expected)
    {
        var utc = ConventionTime.CopenhagenToUtc(DateTime.Parse(wallClock, CultureInfo.InvariantCulture));

        Assert.Equal(DateTimeOffset.Parse(expected, CultureInfo.InvariantCulture).UtcDateTime, utc);
        Assert.Equal(DateTimeKind.Utc, utc.Kind);
    }

    [Fact]
    public void CopenhagenDayCutoffSpans23HoursWhenSpringTimeStarts()
    {
        var start = ConventionTime.CopenhagenToUtc(new DateTime(2027, 3, 27, 4, 0, 0));
        var end = ConventionTime.CopenhagenToUtc(new DateTime(2027, 3, 28, 4, 0, 0));
        Assert.Equal(new DateTime(2027, 3, 27, 3, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2027, 3, 28, 2, 0, 0, DateTimeKind.Utc), end);
        Assert.Equal(TimeSpan.FromHours(23), end - start);
        Assert.False(ConventionTime.ExistsInCopenhagen(new DateTime(2027, 3, 28, 2, 30, 45)));
    }
}
