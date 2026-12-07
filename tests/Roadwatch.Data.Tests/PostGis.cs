using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using Roadwatch.Core;
using Roadwatch.Core.StreetManager;
using Testcontainers.PostgreSql;

namespace Roadwatch.Data.Tests;

/// <summary>
/// One PostGIS container for the whole test run, migrated once. Tests clear the tables before they start.
/// Also compiled into Roadwatch.Api.Tests (linked), so both use the same image and fixtures.
/// </summary>
public sealed class PostGis : IAsyncLifetime
{
    // Same image as the AppHost.
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("pgrouting/pgrouting:17-3.5-3.8.0").Build();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await using var db = NewDb();
        await db.Database.MigrateAsync();
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public string ConnectionString => _container.GetConnectionString();

    public RoadwatchDb NewDb()
    {
        var o = new DbContextOptionsBuilder<RoadwatchDb>();
        RoadwatchDbOptions.Configure(o, _container.GetConnectionString());
        return new RoadwatchDb(o.Options);
    }

    public async Task ResetAsync()
    {
        await using var db = NewDb();
        await db.Database.ExecuteSqlRawAsync("TRUNCATE events, works, work_states, routes, road_links, road_nodes, road_squares, postcodes, places");
    }

    public static IngestItem Item(string fixture)
    {
        var e = StreetManagerEvent.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture)));
        return new IngestItem(e, PermitSnapshot.From(e));
    }

    public static IReadOnlyList<string> Lifecycle() =>
        [.. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures"), "lifecycle-*.json")
            .Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

    /// <summary>The Code-Point Open sample's postcodes, as the importer reads them (the one without a location is skipped).</summary>
    public static List<Core.Postcodes.PostcodePoint> CodePoint() =>
        [.. File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "codepoint-sample.csv"))
            .Select(Core.Postcodes.Postcode.ParseCodePointLine).OfType<Core.Postcodes.PostcodePoint>()];

    /// <summary>
    /// The place samples as the importer reads them: OS Open Names (Newports, Cowes, Southampton…) and OpenStreetMap
    /// (Red Funnel, McDonald's), ways placed at their middle.
    /// </summary>
    public static List<Core.Places.GazetteerEntry> PlaceSamples()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        var names = File.ReadLines(Path.Combine(dir, "opennames-sample.csv")).Select(Core.Places.OpenNames.ParseLine).OfType<Core.Places.GazetteerEntry>();
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "osm-sample.json")));
        var osm = doc.RootElement.EnumerateArray().Select(e =>
        {
            var tags = e.GetProperty("tags").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
            var (lon, lat) = e.TryGetProperty("nodes", out var nodes)
                ? Core.Places.OsmPlaces.Centre([.. nodes.EnumerateArray().Select(n => (n[0].GetDouble(), n[1].GetDouble()))])
                : (e.GetProperty("lon").GetDouble(), e.GetProperty("lat").GetDouble());
            return Core.Places.OsmPlaces.FromTags(tags, lon, lat);
        }).OfType<Core.Places.GazetteerEntry>().ToList();
        return [.. names, .. osm];
    }

    /// <summary>The fixture's road links, as the shapefile reader would produce them.</summary>
    public static List<RoadLinkRecord> Roads()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "roads-godshill.geojson")));
        return [.. doc.RootElement.GetProperty("features").EnumerateArray().Select(f =>
        {
            var p = f.GetProperty("properties");
            var coords = f.GetProperty("geometry").GetProperty("coordinates").EnumerateArray()
                .Select(c => new Coordinate(c[0].GetDouble(), c[1].GetDouble())).ToArray();
            string? S(string name) => p.GetProperty(name).ValueKind == JsonValueKind.String ? p.GetProperty(name).GetString() : null;
            return new RoadLinkRecord(S("identifier")!, S("startNode")!, S("endNode")!, p.GetProperty("length").GetDouble(),
                S("function"), S("formOfWay"), S("name1"), S("roadNumber"), Bng.Factory.CreateLineString(coords));
        })];
    }
}

[CollectionDefinition(nameof(PostGisGroup))]
public sealed class PostGisGroup : ICollectionFixture<PostGis>;
