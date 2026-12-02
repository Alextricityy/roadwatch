// Local development: PostGIS in a container, the API, the web app (Vite, proxying /api), and the archive importer
// (start it from the dashboard).
var builder = DistributedApplication.CreateBuilder(args);

// PostGIS 17 rather than 18: Postgres 18 images moved their data directory, which Aspire's data volume doesn't match yet.
var postgres = builder.AddPostgres("postgres")
    .WithImage("postgis/postgis")
    .WithImageTag("17-3.6")
    .WithDataVolume("roadwatch-postgres")
    .WithLifetime(ContainerLifetime.Persistent);
var db = postgres.AddDatabase("roadwatch");

var api = builder.AddProject<Projects.Roadwatch_Api>("api")
    .WithReference(db)
    .WaitFor(db);

// In production the API serves the built web app itself; here Vite serves it with hot reload and proxies /api.
builder.AddViteApp("web", "../../web")
    .WithReference(api)
    .WaitFor(api);

// The archive cache sits at the repo root (.data/, git-ignored) so a downloaded month survives rebuilds.
var archiveCache = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", ".data", "archive"));
builder.AddProject<Projects.Roadwatch_Importer>("importer")
    .WithReference(db)
    .WaitFor(api) // the API applies migrations on start
    .WithEnvironment("Import__Month", builder.Configuration["Import:Month"] ?? "2026-11")
    .WithEnvironment("Import__Authority", builder.Configuration["Import:Authority"] ?? "2114")
    .WithEnvironment("Import__CacheDir", archiveCache)
    .WithExplicitStart();

builder.Build().Run();
