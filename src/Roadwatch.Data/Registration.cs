using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Roadwatch.Data;

public static class Registration
{
    /// <summary>Connection string name; Aspire's AppHost provides it as <c>ConnectionStrings__roadwatch</c>.</summary>
    public const string ConnectionName = "roadwatch";

    /// <summary>
    /// Registers <see cref="RoadwatchDb"/> with our Npgsql options, then lets Aspire add health checks, retries and
    /// telemetry on top (Enrich rather than Aspire's own Add, which can't take the NetTopologySuite option).
    /// </summary>
    public static IHostApplicationBuilder AddRoadwatchDb(this IHostApplicationBuilder builder)
    {
        var cs = builder.Configuration.GetConnectionString(ConnectionName)
            ?? throw new InvalidOperationException($"No connection string '{ConnectionName}'. Run through the AppHost, or set ConnectionStrings__{ConnectionName}.");
        builder.Services.AddDbContextPool<RoadwatchDb>(o => RoadwatchDbOptions.Configure(o, cs));
        builder.EnrichNpgsqlDbContext<RoadwatchDb>();
        builder.Services.AddScoped<EventIngestor>();
        builder.Services.AddScoped<WorkQueries>();
        builder.Services.AddScoped<RoadImporter>();
        builder.Services.AddScoped<Router>();
        builder.Services.AddScoped<RouteStore>();
        builder.Services.AddScoped<Postcodes>();
        builder.Services.AddScoped<Places>();
        return builder;
    }
}
