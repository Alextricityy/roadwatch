using Roadwatch.Core.StreetManager;

namespace Roadwatch.Data.Tests;

[Collection(nameof(PostGisGroup))]
public sealed class WorkQueryTests(PostGis pg) : IAsyncLifetime
{
    // Around Godshill, Isle of Wight, in WGS84.
    private static readonly LonLatBounds Godshill = new(-1.30, 50.60, -1.20, 50.67);
    private static readonly LonLatBounds Kent = new(0.90, 51.10, 1.10, 51.30);

    public async ValueTask InitializeAsync()
    {
        await pg.ResetAsync();
        await using var db = pg.NewDb();
        await new EventIngestor(db).IngestAsync(
            [.. PostGis.Lifecycle().Append("polygon-169389567.json").Select(PostGis.Item)], "archive", TestContext.Current.CancellationToken);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<IReadOnlyList<WorkFeature>> OnAsync(LonLatBounds bounds, DateOnly day)
    {
        await using var db = pg.NewDb();
        return await new WorkQueries(db).InBoundsOnDayAsync(bounds, day, 100, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Finds_works_in_the_area_on_the_day()
    {
        var works = await OnAsync(Godshill, new DateOnly(2026, 11, 16));
        Assert.Equal(["RF102BT0501000034598", "LQ00214733474"], works.Select(w => w.WorkReference));
        Assert.All(works, w => Assert.Equal(Impact.Closure, w.Impact));
    }

    [Fact]
    public async Task Leaves_out_works_after_their_planned_end()
    {
        // The Roud Road closure is planned to end with 19 Nov; High Street runs to February.
        var works = await OnAsync(Godshill, new DateOnly(2026, 11, 25));
        Assert.Equal(["RF102BT0501000034598"], works.Select(w => w.WorkReference));
    }

    [Fact]
    public async Task Leaves_out_works_elsewhere() => Assert.Empty(await OnAsync(Kent, new DateOnly(2026, 11, 16)));

    [Fact]
    public async Task Returns_wgs84_geojson()
    {
        var work = (await OnAsync(Godshill, new DateOnly(2026, 11, 16)))[0];
        Assert.StartsWith("{\"type\":\"Point\",\"coordinates\":[-1.2", work.GeoJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Summarises_what_is_loaded()
    {
        await using var db = pg.NewDb();
        var s = await new WorkQueries(db).SummaryAsync(TestContext.Current.CancellationToken);
        Assert.Equal(11, s.Events);
        Assert.Equal(2, s.Works);
        Assert.NotNull(s.LatestEvent);
    }
}
