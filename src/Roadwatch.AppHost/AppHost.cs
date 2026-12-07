// Local development: PostGIS in a container, the API, the web app (Vite, proxying /api), and the archive importer
// (start it from the dashboard).
var builder = DistributedApplication.CreateBuilder(args);

// PostgreSQL 17 with PostGIS 3.5 and pgRouting 3.8 (route planning runs in the database; ADR 0008).
// 17 rather than 18: Postgres 18 images moved their data directory, which Aspire's data volume doesn't match yet.
var postgres = builder.AddPostgres("postgres")
    .WithImage("pgrouting/pgrouting")
    .WithImageTag("17-3.5-3.8.0")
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

// Downloads are cached at the repo root (.data/, git-ignored) so they survive rebuilds: a month of the archive is
// about 1 GB, OS Open Roads about 590 MB.
var cache = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", ".data"));
builder.AddProject<Projects.Roadwatch_Importer>("importer")
    .WithReference(db)
    .WaitFor(api) // the API applies migrations on start
    .WithEnvironment("Import__Month", builder.Configuration["Import:Month"] ?? "2026-11")
    .WithEnvironment("Import__Authority", builder.Configuration["Import:Authority"] ?? "2114")
    .WithEnvironment("Import__CacheDir", cache)
    .WithEnvironment("Import__Roads", "true")       // roads for route planning, around the works just loaded
    .WithEnvironment("Import__Postcodes", "true")   // every postcode in GB (~15 MB), for typing one instead of clicking
    .WithEnvironment("Import__Places", "true")      // place names: OS Open Names for GB (~100 MB) and OpenStreetMap…
    .WithEnvironment("Import__OsmRegion", builder.Configuration["Import:OsmRegion"] ?? "europe/united-kingdom/england/isle-of-wight") // …for the Isle of Wight (~9 MB)
    .WithEnvironment("Import__DemoRoute", "true")   // the public demo route
    .WithExplicitStart();

builder.Build().Run();
