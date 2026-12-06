using Roadwatch.Core.StreetManager;
using static Roadwatch.Core.Tests.Fixture;

namespace Roadwatch.Core.Tests;

public class ArchiveMonthTests
{
    [Theory]
    [InlineData("2026-11", "2026-11-01")]
    [InlineData(" 2026-01 ", "2026-01-01")]
    public void A_month_is_that_month(string value, string expected) =>
        Assert.Equal(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), ArchiveMonth.Resolve(value, Utc("2026-12-02T04:00:00Z")));

    [Theory]
    // The cron runs on the 2nd at 04:00 for the month the archive just published.
    [InlineData("2026-12-02T04:00:00Z", "2026-11-01")]
    // January looks back into last year.
    [InlineData("2027-01-02T04:00:00Z", "2026-12-01")]
    // 23:30Z on 31 May is already 1 June in the UK (BST), so "previous" is May.
    [InlineData("2026-05-31T23:30:00Z", "2026-05-01")]
    public void Previous_is_the_month_before_the_current_uk_month(string now, string expected) =>
        Assert.Equal(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), ArchiveMonth.Resolve("previous", Utc(now)));

    [Theory]
    [InlineData("")]
    [InlineData("November")]
    [InlineData("2026-13")]
    [InlineData(null)]
    public void Anything_else_is_null(string? value) => Assert.Null(ArchiveMonth.Resolve(value, Utc("2026-12-02T04:00:00Z")));
}
