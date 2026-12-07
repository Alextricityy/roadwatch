using Roadwatch.Core.Postcodes;

namespace Roadwatch.Data.Tests;

[Collection(nameof(PostGisGroup))]
public sealed class PostcodeTests(PostGis pg) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await pg.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Finds_a_postcode_however_its_typed()
    {
        await using var db = pg.NewDb();
        Assert.Equal(5, await new Postcodes(db).ReplaceAllAsync(PostGis.CodePoint(), Ct));

        var found = await new Postcodes(db).FindAsync(" po383hn ", Ct);

        Assert.NotNull(found);
        Assert.Equal("PO38 3HN", found.Postcode);
        // Godshill, from 452719 E 81971 N.
        Assert.Equal(-1.255904, found.Point.Lon, 6);
        Assert.Equal(50.635058, found.Point.Lat, 6);
    }

    [Theory]
    [InlineData("AB43 1AJ")] // listed, but with no location
    [InlineData("SW1A 1AA")] // not in the sample
    [InlineData("Godshill")] // not a postcode
    public async Task Unknown_postcodes_arent_found(string typed)
    {
        await using var db = pg.NewDb();
        await new Postcodes(db).ReplaceAllAsync(PostGis.CodePoint(), Ct);

        Assert.Null(await new Postcodes(db).FindAsync(typed, Ct));
    }

    [Fact]
    public async Task A_new_release_replaces_the_old_one()
    {
        await using var db = pg.NewDb();
        await new Postcodes(db).ReplaceAllAsync(PostGis.CodePoint(), Ct);

        // A postcode that's been terminated is missing from the next release.
        await new Postcodes(db).ReplaceAllAsync(PostGis.CodePoint().Where(p => p.Postcode != "PO30 1AE"), Ct);

        Assert.Null(await new Postcodes(db).FindAsync("PO30 1AE", Ct));
        Assert.NotNull(await new Postcodes(db).FindAsync("PO38 3HN", Ct));
    }

    [Fact]
    public async Task A_route_can_be_planned_between_two_postcodes()
    {
        await using var db = pg.NewDb();
        await new RoadImporter(db).ImportAsync(PostGis.Roads(), Ct);
        await new Postcodes(db).ReplaceAllAsync(PostGis.CodePoint(), Ct);

        var from = (await new Postcodes(db).FindAsync("PO38 3LR", Ct))!;
        var to = (await new Postcodes(db).FindAsync("PO38 3AA", Ct))!;
        var plan = await new Router(db).PlanAsync([from.Point, to.Point], Ct);

        Assert.InRange(plan.LengthM, 4000, 9000);
    }
}
