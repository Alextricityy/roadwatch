using NetTopologySuite.Geometries;
using Roadwatch.Core.StreetManager;
using static Roadwatch.Core.Tests.Fixture;

namespace Roadwatch.Core.Tests;

public class PermitSnapshotTests
{
    [Fact]
    public void Maps_a_real_permit_event()
    {
        var p = Permit(WorkStart);

        Assert.Equal("RF102BT0501000034598", p.WorkReference);
        Assert.Equal("RF102BT0501000034598-02", p.PermitReference);
        Assert.Equal("ISLE OF WIGHT COUNCIL", p.HighwayAuthority);
        Assert.Equal("2114", p.HighwayAuthoritySwaCode);
        Assert.Equal("HIGH STREET", p.StreetName);
        Assert.Equal("GODSHILL", p.Town);
        Assert.Equal(3, p.RoadCategory);
        Assert.Equal("major", p.WorkCategory);
        Assert.Equal("road_closure", p.TrafficManagement);
        Assert.Equal("in_progress", p.WorkStatus);
        Assert.Equal("granted", p.PermitStatus);
        Assert.Equal(Utc("2026-11-04T08:00:00Z"), p.ActualStart);
        Assert.Null(p.ActualEnd);
        Assert.Equal(168382421, p.EventReference);
    }

    [Fact]
    public void Empty_strings_count_as_missing() => Assert.Null(Permit(WorkStart).AreaName);

    [Fact]
    public void An_explicit_midnight_end_time_is_kept_as_given()
    {
        // proposed_end_time is 2027-02-02T00:00Z: explicitly midnight, so the window ends as 2 Feb begins.
        var p = Permit(WorkStart);
        Assert.Equal(Utc("2026-11-02T00:00:00Z"), p.PlannedStart);
        Assert.Equal(Utc("2027-02-02T00:00:00Z"), p.PlannedEnd);
    }

    [Fact]
    public void An_end_date_without_a_time_runs_to_the_end_of_that_day()
    {
        var p = Permit(PolygonEvent);
        Assert.Equal(Utc("2026-11-15T10:15:00Z"), p.PlannedStart);
        Assert.Equal(Utc("2026-11-20T00:00:00Z"), p.PlannedEnd); // end date 19 Nov, no time
    }

    [Fact]
    public void Reads_points_and_polygons_in_british_national_grid()
    {
        var point = Assert.IsType<Point>(Permit(WorkStart).Location);
        Assert.Equal(Bng.Srid, point.SRID);
        Assert.Equal(453094, point.X);
        Assert.Equal(81672, point.Y);

        var polygon = Assert.IsType<Polygon>(Permit(PolygonEvent).Location);
        Assert.Equal(Bng.Srid, polygon.SRID);
        Assert.True(polygon.IsValid);
    }

    [Fact]
    public void A_permit_alteration_can_move_the_works()
    {
        var before = Permit(WorkStart).Location!;
        var after = Permit(Alteration).Location!;
        Assert.True(before.Distance(after) > 100, "the alteration moved the point about 330 m");
    }

    [Fact]
    public void Current_traffic_management_decides_the_impact_when_reported()
    {
        // The road is planned as a closure, but reopens on Friday afternoons and closes again on Monday mornings.
        Assert.Equal(Impact.Closure, Permit(WorkStart).Impact);

        var friday = Permit(ReopenedFriday);
        Assert.Equal("road_closure", friday.TrafficManagement);
        Assert.Equal("no_carriageway_incursion", friday.CurrentTrafficManagement);
        Assert.Equal(Impact.None, friday.Impact);

        Assert.Equal(Impact.Closure, Permit(ClosedMonday).Impact);
    }

    [Fact]
    public void Every_lifecycle_event_maps()
    {
        foreach (var name in Lifecycle())
            Assert.Equal("RF102BT0501000034598", Permit(name).WorkReference);
    }

    [Fact]
    public void Refuses_events_that_are_not_permits()
    {
        var activity = StreetManagerEvent.Parse(Text(WorkStart).Replace("\"object_type\":\"PERMIT\"", "\"object_type\":\"ACTIVITY\"", StringComparison.Ordinal));
        Assert.Throws<FormatException>(() => PermitSnapshot.From(activity));
    }
}
