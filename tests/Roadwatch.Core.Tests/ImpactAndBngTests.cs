using Roadwatch.Core.StreetManager;

namespace Roadwatch.Core.Tests;

public class ImpactTests
{
    [Theory]
    [InlineData("road_closure", Impact.Closure)]
    [InlineData("lane_closure", Impact.High)]
    [InlineData("contra_flow", Impact.High)]
    [InlineData("two_way_signals", Impact.Medium)]
    [InlineData("multi_way_signals", Impact.Medium)]
    [InlineData("stop_go_boards", Impact.Medium)]
    [InlineData("convoy_workings", Impact.Medium)]
    [InlineData("give_and_take", Impact.Low)]
    [InlineData("priority_working", Impact.Low)]
    [InlineData("some_carriageway_incursion", Impact.Low)]
    [InlineData("temp_obstruction_15_minute_delay", Impact.Low)]
    [InlineData("no_carriageway_incursion", Impact.None)]
    [InlineData("something_new_from_dft", Impact.Unknown)]
    [InlineData(null, Impact.Unknown)]
    public void Rates_every_traffic_management_type(string? type, Impact expected) => Assert.Equal(expected, ImpactRating.Of(type));

    [Fact]
    public void A_closure_outranks_everything() =>
        Assert.True(Enum.GetValues<Impact>().All(i => i <= Impact.Closure));
}

public class BngTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("POINT EMPTY")]
    [InlineData("POINT(not numbers)")]
    [InlineData("{\"type\":\"Point\",\"coordinates\":[1,2]}")]
    public void Unusable_locations_read_as_null(string? wkt) => Assert.Null(Bng.ReadWkt(wkt));

    [Fact]
    public void Lines_keep_their_vertices()
    {
        var line = Bng.ReadWkt("LINESTRING(459193.97 84399.95,459211.26 84406.04,459217.82 84422.53)")!;
        Assert.Equal("LineString", line.GeometryType);
        Assert.Equal(3, line.NumPoints);
        Assert.Equal(Bng.Srid, line.SRID);
    }
}
