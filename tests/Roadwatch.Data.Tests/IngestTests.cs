using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace Roadwatch.Data.Tests;

[Collection(nameof(PostGisGroup))]
public sealed class IngestTests(PostGis pg) : IAsyncLifetime
{
    private const string Godshill = "RF102BT0501000034598";
    private const long LatestEvent = 170450629;

    public async ValueTask InitializeAsync() => await pg.ResetAsync();
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<IngestResult> IngestAsync(params string[] fixtures)
    {
        await using var db = pg.NewDb();
        return await new EventIngestor(db).IngestAsync([.. fixtures.Select(PostGis.Item)], "archive", TestContext.Current.CancellationToken);
    }

    private async Task<Work> WorkAsync()
    {
        await using var db = pg.NewDb();
        return await db.Works.AsNoTracking().SingleAsync(w => w.WorkReference == Godshill, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_lifecycle_becomes_one_work_at_its_latest_snapshot()
    {
        var result = await IngestAsync([.. PostGis.Lifecycle()]);

        Assert.Equal(10, result.NewEvents);
        Assert.Equal(1, result.WorksChanged);
        var work = await WorkAsync();
        Assert.Equal(LatestEvent, work.LastEventReference);
        Assert.Equal("road_closure", work.CurrentTrafficManagement);
        var point = Assert.IsType<Point>(work.Location);
        Assert.Equal(27700, point.SRID);
        Assert.Equal(452803.97, point.X, 0.01); // the altered location, not the original
    }

    [Fact]
    public async Task Replaying_the_same_events_changes_nothing()
    {
        await IngestAsync([.. PostGis.Lifecycle()]);
        var again = await IngestAsync([.. PostGis.Lifecycle()]);

        Assert.Equal(10, again.Received);
        Assert.Equal(0, again.NewEvents);
        Assert.Equal(0, again.WorksChanged);
    }

    [Fact]
    public async Task Every_event_is_a_point_on_the_works_timeline_once()
    {
        await IngestAsync([.. PostGis.Lifecycle()]);
        await IngestAsync([.. PostGis.Lifecycle()]);

        await using var db = pg.NewDb();
        var states = await db.WorkStates.AsNoTracking().Where(s => s.WorkReference == Godshill)
            .OrderBy(s => s.EffectiveFrom).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(10, states.Count);
        Assert.Equal("road_closure", states[0].TrafficManagement);              // work start: the planned closure
        Assert.Equal("no_carriageway_incursion", states[2].TrafficManagement);  // reopened on the Friday afternoon
    }

    [Fact]
    public async Task An_older_event_arriving_late_does_not_overwrite_a_newer_one()
    {
        var lifecycle = PostGis.Lifecycle();
        await IngestAsync(lifecycle[^1]);            // newest first (the live feed)
        var late = await IngestAsync(lifecycle[0]);  // then the oldest (an archive backfill)

        Assert.Equal(1, late.NewEvents);             // still logged
        Assert.Equal(0, late.WorksChanged);          // but the work stays at its newest snapshot
        Assert.Equal(LatestEvent, (await WorkAsync()).LastEventReference);
    }

    [Fact]
    public async Task The_same_event_twice_in_one_batch_is_fine()
    {
        var first = PostGis.Lifecycle()[0];
        var result = await IngestAsync(first, first);
        Assert.Equal(1, result.NewEvents);
        Assert.Equal(1, result.WorksChanged);
    }

    [Fact]
    public async Task The_event_log_keeps_the_original_json()
    {
        await IngestAsync(PostGis.Lifecycle()[0]);
        await using var db = pg.NewDb();
        var stored = await db.Events.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal("archive", stored.Source);
        Assert.Equal(Godshill, stored.WorkReference);
        Assert.Contains("\"street_name\": \"HIGH STREET\"", stored.Payload, StringComparison.Ordinal); // jsonb normalises spacing
    }
}
