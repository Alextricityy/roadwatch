using Roadwatch.Core.Roads;
using Roadwatch.Core.Routes;

namespace Roadwatch.Core.Tests;

public sealed class RouteTokenTests
{
    [Fact]
    public void Tokens_are_long_random_and_url_safe()
    {
        var a = RouteToken.New();
        var b = RouteToken.New();
        Assert.Equal(22, a.Length);
        Assert.NotEqual(a, b);
        Assert.True(RouteToken.LooksValid(a));
        Assert.DoesNotContain('+', a + b);
        Assert.DoesNotContain('/', a + b);
    }

    [Fact]
    public void Only_the_hash_is_stored_and_it_is_stable()
    {
        Assert.Equal(RouteToken.Hash("abc"), RouteToken.Hash("abc"));
        Assert.NotEqual(RouteToken.Hash("abc"), RouteToken.Hash("abd"));
        Assert.Equal(32, RouteToken.Hash("abc").Length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("short")]
    [InlineData("has spaces in it")]
    [InlineData("../../etc/passwd")]
    public void Rejects_things_that_cannot_be_tokens(string? token) => Assert.False(RouteToken.LooksValid(token));
}

public sealed class RoadCostTests
{
    [Fact]
    public void A_roads_are_quicker_than_lanes_for_the_same_distance() =>
        Assert.True(RoadCost.Seconds("A Road", "Single Carriageway", 1000) < RoadCost.Seconds("Local Road", "Single Carriageway", 1000));

    [Fact]
    public void A_dual_carriageway_beats_a_single_one() =>
        Assert.True(RoadCost.Seconds("A Road", "Dual Carriageway", 1000) < RoadCost.Seconds("A Road", "Single Carriageway", 1000));

    [Fact]
    public void Roundabouts_are_slow_whatever_the_road() => Assert.Equal(15, RoadCost.Mph("A Road", "Roundabout"));

    [Fact]
    public void Busways_are_never_used() => Assert.Equal(RoadCost.Impassable, RoadCost.Seconds("A Road", "Guided Busway", 100));

    [Fact]
    public void A_mile_of_a_road_at_42_mph_takes_about_86_seconds() =>
        Assert.Equal(1609.344 / (42 * 0.44704), RoadCost.Seconds("A Road", "Single Carriageway", 1609.344), 3);
}

public sealed class OsGridTests
{
    [Theory]
    [InlineData(452_800, 81_900, "SZ")]   // Godshill, Isle of Wight
    [InlineData(530_000, 180_000, "TQ")]  // London
    [InlineData(325_000, 673_000, "NT")]  // Edinburgh
    [InlineData(146_000, 31_000, "SW")]   // Land's End
    [InlineData(344_000, 1_010_000, "HY")] // Kirkwall, Orkney
    public void Names_the_100km_square(double e, double n, string square) => Assert.Equal(square, OsGrid.Square(e, n));

    [Fact]
    public void Lists_every_square_a_box_touches() =>
        Assert.Equal(["SZ", "TV", "SU", "TQ"], OsGrid.Squares(450_000, 80_000, 520_000, 120_000).Select(s => s.Name));

    [Fact]
    public void Knows_each_squares_bounds() =>
        Assert.Equal(new NetTopologySuite.Geometries.Envelope(400_000, 500_000, 0, 100_000), OsGrid.Squares(452_800, 81_900, 452_800, 81_900)[0].Bounds);

    [Fact]
    public void Refuses_points_off_the_grid() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => OsGrid.Square(-5, 100));
}
