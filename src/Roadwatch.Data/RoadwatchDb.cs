using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Roadwatch.Core;

namespace Roadwatch.Data;

public sealed class RoadwatchDb(DbContextOptions<RoadwatchDb> options) : DbContext(options)
{
    public DbSet<StoredEvent> Events => Set<StoredEvent>();
    public DbSet<Work> Works => Set<Work>();
    public DbSet<WorkState> WorkStates => Set<WorkState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var b = modelBuilder;
        b.HasPostgresExtension("postgis");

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
