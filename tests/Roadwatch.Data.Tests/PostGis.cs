using Microsoft.EntityFrameworkCore;
using Roadwatch.Core.StreetManager;
using Testcontainers.PostgreSql;

namespace Roadwatch.Data.Tests;

/// <summary>One PostGIS container for the whole test run, migrated once. Tests clear the tables before they start.</summary>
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

    public RoadwatchDb NewDb()
    {
        var o = new DbContextOptionsBuilder<RoadwatchDb>();
        RoadwatchDbOptions.Configure(o, _container.GetConnectionString());
        return new RoadwatchDb(o.Options);
    }

    public async Task ResetAsync()
    {
        await using var db = NewDb();
        await db.Database.ExecuteSqlRawAsync("TRUNCATE events, works, work_states, routes, road_links, road_nodes, road_squares");
    }

    public static IngestItem Item(string fixture)
    {
        var e = StreetManagerEvent.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture)));
        return new IngestItem(e, PermitSnapshot.From(e));
    }

    public static IReadOnlyList<string> Lifecycle() =>
        [.. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures"), "lifecycle-*.json")
            .Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];
}

[CollectionDefinition(nameof(PostGisGroup))]
public sealed class PostGisGroup : ICollectionFixture<PostGis>;
