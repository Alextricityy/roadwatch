using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Roadwatch.Core;

namespace Roadwatch.Data;

public sealed class RoadwatchDb(DbContextOptions<RoadwatchDb> options) : DbContext(options)
{
    public DbSet<StoredEvent> Events => Set<StoredEvent>();
    public DbSet<Work> Works => Set<Work>();
    public DbSet<WorkState> WorkStates => Set<WorkState>();
    public DbSet<RoadNode> RoadNodes => Set<RoadNode>();
    public DbSet<RoadLink> RoadLinks => Set<RoadLink>();
    public DbSet<RoadSquare> RoadSquares => Set<RoadSquare>();
    public DbSet<SavedRoute> Routes => Set<SavedRoute>();
    public DbSet<PostcodeLocation> Postcodes => Set<PostcodeLocation>();
    public DbSet<Place> Places => Set<Place>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var b = modelBuilder;
        b.HasPostgresExtension("postgis");
        b.HasPostgresExtension("pgrouting");
        b.HasPostgresExtension("pg_trgm");

        b.Entity<StoredEvent>(e =>
        {
            e.ToTable("events");
            e.HasKey(x => x.EventReference);
            e.Property(x => x.EventReference).ValueGeneratedNever();
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.Property(x => x.ReceivedAt).HasDefaultValueSql("now()");
            e.HasIndex(x => x.WorkReference);
            e.HasIndex(x => x.EventTime);
        });

        b.Entity<Work>(e =>
        {
            e.ToTable("works");
            e.HasKey(x => x.WorkReference);
            e.Property(x => x.Location).HasColumnType($"geometry(Geometry,{Bng.Srid})");
            e.HasIndex(x => x.Location).HasMethod("gist");
            e.HasIndex(x => x.HighwayAuthoritySwaCode);
            e.HasIndex(x => new { x.PlannedStart, x.PlannedEnd });
            e.HasIndex(x => x.WorkStatus);
        });

        b.Entity<WorkState>(e =>
        {
            e.ToTable("work_states");
            e.HasKey(x => x.EventReference);
            e.Property(x => x.EventReference).ValueGeneratedNever();
            e.HasIndex(x => new { x.WorkReference, x.EffectiveFrom });
        });

        b.Entity<RoadNode>(e =>
        {
            e.ToTable("road_nodes");
            e.Property(x => x.Location).HasColumnType($"geometry(Point,{Bng.Srid})");
            e.HasIndex(x => x.OsId).IsUnique();
            e.HasIndex(x => x.Location).HasMethod("gist");
        });

        b.Entity<RoadLink>(e =>
        {
            e.ToTable("road_links");
            e.Property(x => x.Geometry).HasColumnType($"geometry(LineString,{Bng.Srid})");
            e.HasIndex(x => x.OsId).IsUnique();
            e.HasIndex(x => x.Geometry).HasMethod("gist");
        });

        b.Entity<RoadSquare>(e =>
        {
            e.ToTable("road_squares");
            e.HasKey(x => x.Name);
            e.Property(x => x.ImportedAt).HasDefaultValueSql("now()");
        });

        // Looked up by exact key only, so no spatial index.
        b.Entity<PostcodeLocation>(e =>
        {
            e.ToTable("postcodes");
            e.HasKey(x => x.Postcode);
            e.Property(x => x.Location).HasColumnType($"geometry(Point,{Bng.Srid})");
        });

        // Searched by trigrams of the search text ("starts a word" is a LIKE, which a trigram index serves), and the
        // nearest settlement found by distance, for places whose source doesn't say what town they're in.
        b.Entity<Place>(e =>
        {
            e.ToTable("places");
            e.Property(x => x.Location).HasColumnType($"geometry(Point,{Bng.Srid})");
            e.HasIndex(x => x.Search).HasMethod("gin").HasOperators("gin_trgm_ops");
            e.HasIndex(x => x.Location).HasMethod("gist").HasFilter("weight > 1");
        });

        b.Entity<SavedRoute>(e =>
        {
            e.ToTable("routes");
            e.Property(x => x.Waypoints).HasColumnType("jsonb");
            e.Property(x => x.Line).HasColumnType($"geometry(LineString,{Bng.Srid})");
            e.Property(x => x.Corridor).HasColumnType($"geometry(Geometry,{Bng.Srid})");
            e.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
            e.Property(x => x.LastViewedAt).HasDefaultValueSql("now()");
            e.HasIndex(x => x.TokenHash).IsUnique();
        });
    }
}

public static class RoadwatchDbOptions
{
    /// <summary>The one place the Npgsql options are set, so the app, the importer, tests and design time agree.</summary>
    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder o, string connectionString) =>
        o.UseNpgsql(connectionString, n => n.UseNetTopologySuite().MigrationsHistoryTable("__ef_migrations"))
         .UseSnakeCaseNamingConvention();
}

/// <summary>Lets <c>dotnet ef</c> build the model without the app's configuration. Never connects.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<RoadwatchDb>
{
    public RoadwatchDb CreateDbContext(string[] args)
    {
        var o = new DbContextOptionsBuilder<RoadwatchDb>();
        RoadwatchDbOptions.Configure(o, "Host=localhost;Database=roadwatch");
        return new RoadwatchDb(o.Options);
    }
}
