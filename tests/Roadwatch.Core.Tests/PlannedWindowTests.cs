using Roadwatch.Core.StreetManager;
using static Roadwatch.Core.Tests.Fixture;

namespace Roadwatch.Core.Tests;

public class PlannedWindowTests
{
    [Fact]
    public void A_time_wins_over_its_date()
    {
        var (start, end) = PlannedWindow.From(
            Utc("2026-11-15T00:00:00Z"), Utc("2026-11-15T10:15:00Z"), Utc("2026-11-16T00:00:00Z"), Utc("2026-11-16T15:30:00Z"));
        Assert.Equal(Utc("2026-11-15T10:15:00Z"), start);
        Assert.Equal(Utc("2026-11-16T15:30:00Z"), end);
    }

    [Theory]
    // In winter UK midnight is 00:00Z; the window runs to the next one.
    [InlineData("2026-11-19T00:00:00Z", "2026-11-20T00:00:00Z")]
    // In summer a date arrives as 23:00Z the evening before (16 Aug BST), and the end is 23:00Z on the 16th.
    [InlineData("2026-08-15T23:00:00Z", "2026-08-16T23:00:00Z")]
    // Clocks go back on Sunday 25 Oct 2026: that day is 25 hours long.
    [InlineData("2026-10-24T23:00:00Z", "2026-10-26T00:00:00Z")]
    // Clocks go forward on Sunday 29 Mar 2026: that day is 23 hours long.
    [InlineData("2026-03-29T00:00:00Z", "2026-03-29T23:00:00Z")]
    public void An_end_date_alone_means_the_end_of_that_uk_day(string endDate, string expectedEnd)
    {
        var (_, end) = PlannedWindow.From(Utc("2026-01-01T00:00:00Z"), null, Utc(endDate), null);
        Assert.Equal(Utc(expectedEnd), end);
    }

    [Fact]
    public void An_end_date_that_carries_a_time_is_used_as_is()
    {
        // About half the island's permits put the time inside the "date" field and leave the time null.
        var (_, end) = PlannedWindow.From(Utc("2026-11-01T00:00:00Z"), null, Utc("2026-11-06T15:30:00Z"), null);
        Assert.Equal(Utc("2026-11-06T15:30:00Z"), end);
    }

    [Fact]
    public void An_end_before_the_start_is_dropped()
    {
        var (start, end) = PlannedWindow.From(Utc("2026-11-10T09:00:00Z"), null, null, Utc("2026-11-09T09:00:00Z"));
        Assert.Equal(Utc("2026-11-10T09:00:00Z"), start);
        Assert.Null(end);
    }

    [Fact]
    public void Missing_dates_stay_missing() => Assert.Equal((null, null), PlannedWindow.From(null, null, null, null));

    [Fact]
    public void Uk_start_of_day_follows_the_clocks()
    {
        Assert.Equal(Utc("2026-01-15T00:00:00Z"), UkTime.StartOfDay(new DateOnly(2026, 1, 15)));
        Assert.Equal(Utc("2026-07-14T23:00:00Z"), UkTime.StartOfDay(new DateOnly(2026, 7, 15)));
    }
}
