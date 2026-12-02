using Roadwatch.Core.StreetManager;

namespace Roadwatch.Data.Tests;

/// <summary>
/// Two real Godshill works: the High Street closure (RF…) that reopens on Friday afternoons and closes again on Monday
/// mornings, and a Roud Road closure (LQ…) that started on Sun 15 Nov and stopped at 12:04 on Wed 18 Nov.
/// </summary>
[Collection(nameof(PostGisGroup))]
public sealed class WorkQueryTests(PostGis pg) : IAsyncLifetime
{
    private const string HighStreet = "RF102BT0501000034598";
    private const string RoudRoad = "LQ00214733474";
    private const string RoudRoadStopped = "stop-169613352.json";

    // Around Godshill, Isle of Wight, in WGS84.
    private static readonly LonLatBounds Godshill = new(-1.30, 50.60, -1.20, 50.67);
    private static readonly LonLatBounds Kent = new(0.90, 51.10, 1.10, 51.30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await pg.ResetAsync();
        await IngestAsync([.. PostGis.Lifecycle(), "polygon-169389567.json", RoudRoadStopped]);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task IngestAsync(IEnumerable<string> fixtures)
    {
        await using var db = pg.NewDb();
        await new EventIngestor(db).IngestAsync([.. fixtures.Select(PostGis.Item)], "archive", Ct);
    }

    private async Task<IReadOnlyList<WorkFeature>> OnAsync(LonLatBounds bounds, int novemberDay)
    {
        await using var db = pg.NewDb();
        return await new WorkQueries(db).InBoundsOnDayAsync(bounds, new DateOnly(2026, 11, novemberDay), 100, Ct);
    }

    [Fact]
    public async Task Finds_works_in_the_area_on_the_day()
    {
        var works = await OnAsync(Godshill, 16);
        Assert.Equal([HighStreet, RoudRoad], works.Select(w => w.WorkReference));
        Assert.All(works, w => Assert.Equal(Impact.Closure, w.Impact));
    }

    [Fact]
    public async Task Leaves_out_works_before_they_start_and_after_they_stop()
    {
        Assert.Equal([HighStreet], (await OnAsync(Godshill, 14)).Select(w => w.WorkReference));           // Roud Road starts on the 15th
        Assert.Equal([HighStreet, RoudRoad], (await OnAsync(Godshill, 18)).Select(w => w.WorkReference)); // stopped at 12:04
        Assert.Equal([HighStreet], (await OnAsync(Godshill, 19)).Select(w => w.WorkReference));
    }

    [Theory]
    [InlineData(13, Impact.Closure)] // Friday: closed until 14:46, so a closure that day
    [InlineData(14, Impact.None)]    // Saturday: reopened, only footway works
    [InlineData(15, Impact.None)]    // Sunday
    [InlineData(16, Impact.Closure)] // Monday: closed again from 06:58
    [InlineData(22, Impact.Low)]     // the next weekend it reopened with some carriageway incursion
    public async Task Impact_is_the_worst_on_that_day_not_the_latest(int day, Impact expected)
    {
        var highStreet = (await OnAsync(Godshill, day)).Single(w => w.WorkReference == HighStreet);
        Assert.Equal(expected, highStreet.Impact);
    }

    [Fact]
    public async Task A_work_still_in_progress_after_its_planned_end_is_overrunning()
    {
        // Without the stop event, Roud Road is still "in progress" after its planned end (the end of the 19th) as of the newest
        // data (30 Nov), so it stays on the map, flagged.
        await pg.ResetAsync();
        await IngestAsync([.. PostGis.Lifecycle(), "polygon-169389567.json"]);

        var works = await OnAsync(Godshill, 25);
        Assert.True(works.Single(w => w.WorkReference == RoudRoad).Overrunning);
        Assert.False(works.Single(w => w.WorkReference == HighStreet).Overrunning);
    }

    [Fact]
    public async Task Leaves_out_works_elsewhere() => Assert.Empty(await OnAsync(Kent, 16));

    [Fact]
    public async Task Returns_wgs84_geojson()
    {
        var work = (await OnAsync(Godshill, 16))[0];
        Assert.StartsWith("{\"type\":\"Point\",\"coordinates\":[-1.2", work.GeoJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Counts_works_per_day_by_impact()
    {
        await using var db = pg.NewDb();
        var days = await new WorkQueries(db).DaysAsync(Godshill, new DateOnly(2026, 11, 13), new DateOnly(2026, 11, 19), Ct);

        Assert.Equal(7, days.Count);
        Assert.Equal(new Dictionary<Impact, int> { [Impact.Closure] = 1 }, days[0].ByImpact);                    // Fri 13
        Assert.Equal(new Dictionary<Impact, int> { [Impact.None] = 1 }, days[1].ByImpact);                       // Sat 14
        Assert.Equal(new Dictionary<Impact, int> { [Impact.None] = 1, [Impact.Closure] = 1 }, days[2].ByImpact); // Sun 15
        Assert.Equal(new Dictionary<Impact, int> { [Impact.Closure] = 2 }, days[3].ByImpact);                    // Mon 16
        Assert.Equal(1, days[6].Total);                                                                          // Thu 19
    }

    [Fact]
    public async Task Rejects_too_many_days()
    {
        await using var db = pg.NewDb();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => new WorkQueries(db).DaysAsync(
            Godshill, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), Ct));
    }

    [Fact]
    public async Task Detail_has_the_whole_timeline()
    {
        await using var db = pg.NewDb();
        var detail = await new WorkQueries(db).DetailAsync(HighStreet, Ct);

        Assert.NotNull(detail);
        Assert.Equal("ISLE OF WIGHT COUNCIL", detail.HighwayAuthority);
        Assert.Equal(10, detail.Timeline.Count);
        Assert.Equal("WORK_START", detail.Timeline[0].EventType);
        Assert.Equal(Impact.None, detail.Timeline[2].Impact); // the first Friday reopening
        Assert.Equal(Impact.Closure, detail.Work.Impact);     // closed again as of the newest data (Mon 30 Nov)
    }

    [Fact]
    public async Task Detail_of_an_unknown_work_is_null()
    {
        await using var db = pg.NewDb();
        Assert.Null(await new WorkQueries(db).DetailAsync("NOPE", Ct));
    }

    [Fact]
    public async Task Summarises_what_is_loaded()
    {
        await using var db = pg.NewDb();
        var s = await new WorkQueries(db).SummaryAsync(Ct);
        Assert.Equal(12, s.Events);
        Assert.Equal(2, s.Works);
        Assert.NotNull(s.LatestEvent);
        var iow = Assert.Single(s.Authorities);
        Assert.Equal(("ISLE OF WIGHT COUNCIL", "2114", 2L), (iow.Name, iow.SwaCode, iow.Works));
        Assert.NotNull(iow.Bounds);
        Assert.InRange(iow.Bounds.Value.MinLon, -1.3, -1.2);
        Assert.InRange(iow.Bounds.Value.MinLat, 50.6, 50.7);
    }
}
