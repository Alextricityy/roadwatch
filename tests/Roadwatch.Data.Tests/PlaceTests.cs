using Roadwatch.Core.Places;

namespace Roadwatch.Data.Tests;

[Collection(nameof(PostGisGroup))]
public sealed class PlaceTests(PostGis pg) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Newport, Isle of Wight (St James's Square), and Cardiff.
    private static readonly LonLat NewportIow = new(-1.2936, 50.7003);
    private static readonly LonLat Cardiff = new(-3.18, 51.48);

    public async ValueTask InitializeAsync()
    {
        await pg.ResetAsync();
        await using var db = pg.NewDb();
        Assert.Equal(19, await new Places(db).ReplaceAllAsync(PostGis.PlaceSamples(), Ct)); // 10 from OS, 9 from OSM
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<IReadOnlyList<PlaceMatch>> Search(string typed, LonLat? near)
    {
        await using var db = pg.NewDb();
        return await new Places(db).SearchAsync(typed, near, ct: Ct);
    }

    [Fact]
    public async Task Red_Funnel_finds_its_terminals_then_what_it_runs()
    {
        var found = await Search("red funnel", NewportIow);

        Assert.Equal(["Red Funnel", "Red Funnel Terminal 1", "Steam", "Cowes Red Jet Terminal"], found.Select(p => p.Name));
        // Names first, nearest first; then places found by their operator.
        Assert.Equal("Ferry terminal", found[0].Kind);
    }

    [Fact]
    public async Task McDonalds_finds_the_nearest_first_however_its_typed()
    {
        var found = await Search("Mcdonalds", NewportIow);

        Assert.Equal(["Newport", "Newport", "Ryde"], found.Select(p => p.Detail));
        Assert.All(found, p => Assert.Equal(("McDonald's", "Fast food"), (p.Name, p.Kind)));
        Assert.Equal(found, await Search("mcdonald's", NewportIow));
        Assert.Equal(3, (await Search("mcdon", NewportIow)).Count); // as it's being typed
    }

    [Fact]
    public async Task The_same_name_is_found_nearest_the_map_first()
    {
        Assert.Equal("Isle of Wight", (await Search("newport", NewportIow))[0].Detail);
        Assert.Equal("Casnewydd - Newport", (await Search("newport", Cardiff))[0].Detail);
        // With no map position, the bigger place.
        Assert.Equal("City", (await Search("newport", null))[0].Kind);
    }

    [Fact]
    public async Task A_city_reaches_further_than_a_street()
    {
        // From Newport on the Isle of Wight, Newport in Wales (190 km away) comes before Newport Road in Cowes (5 km).
        var found = await Search("newport", NewportIow);

        Assert.Equal(["Newport", "Newport", "Newport Road"], found.Select(p => p.Name));
        Assert.Equal(["Town", "City", "Road"], found.Select(p => p.Kind));
    }

    [Fact]
    public async Task A_road_listed_in_sections_shows_once()
    {
        var found = await Search("newport road", NewportIow);

        var road = Assert.Single(found);
        Assert.Equal(("Newport Road", "Road", "Cowes"), (road.Name, road.Kind, road.Detail));
    }

    [Fact]
    public async Task A_shop_beats_the_car_park_named_after_it()
    {
        // IKEA Southampton is a building tagged shop=furniture; its multi-storey car park next door is also "IKEA".
        // Searching from the car park itself, it comes first even counted as three times as far.
        var found = Assert.Single(await Search("ikea", new LonLat(-1.41005, 50.9021)));

        Assert.Equal(("IKEA", "Furniture", "Southampton"), (found.Name, found.Kind, found.Detail));
    }

    [Fact]
    public async Task A_place_with_no_address_is_named_by_the_nearest_town()
    {
        var steam = Assert.Single(await Search("steam", NewportIow));

        Assert.Equal("East Cowes", steam.Detail);
    }

    [Fact]
    public async Task Found_by_its_Welsh_name_too()
    {
        var found = Assert.Single(await Search("casnewydd", NewportIow));

        Assert.Equal(("Newport", "City"), (found.Name, found.Kind));
        Assert.Equal(-2.996742, found.Point.Lon, 6);
        Assert.Equal(51.587902, found.Point.Lat, 6); // from 331042 E 188143 N
    }

    [Theory]
    [InlineData("macdonalds", "McDonald's")]
    [InlineData("red funel", "Red Funnel")]
    [InlineData("casnewyd", "Newport")]
    public async Task A_misspelt_name_finds_the_nearest_spelling(string typed, string expected) =>
        Assert.Equal(expected, (await Search(typed, NewportIow))[0].Name);

    [Theory]
    [InlineData("")]
    [InlineData("ne")]
    [InlineData("'!")]
    [InlineData("zzzz")]
    [InlineData("a e i o s t")]
    [InlineData("qwertyuiop")]
    public async Task Short_or_unknown_text_finds_nothing(string typed) => Assert.Empty(await Search(typed, NewportIow));

    [Fact]
    public async Task Words_can_come_in_any_order()
    {
        var found = await Search("terminal red", NewportIow);

        Assert.Equal(["Cowes Red Jet Terminal", "Red Funnel Terminal 1"], found.Select(p => p.Name)); // Cowes is nearer
    }

    [Fact]
    public async Task A_new_import_replaces_the_old_one()
    {
        await using var db = pg.NewDb();
        await new Places(db).ReplaceAllAsync(PostGis.PlaceSamples().Where(p => p.Name != "Steam"), Ct);

        Assert.Empty(await Search("steam", NewportIow));
        Assert.NotEmpty(await Search("cowes", NewportIow));
    }
}
