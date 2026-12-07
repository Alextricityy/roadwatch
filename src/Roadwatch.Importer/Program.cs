// Loads data into Roadwatch's database. Each step runs when asked for, in this order:
//
//   works  a month of the Street Manager archive         --month 2026-11|previous [--authority 2114] [--delete-archive]
//   roads  OS Open Roads around the areas with works     --roads
//   postcodes  OS Code-Point Open, all of GB              --postcodes
//   places OS Open Names (GB) and OpenStreetMap places    --places [--osm-region europe/united-kingdom/england]
//   demo   (re)plan the public demo route                --demo-route
//
//   dotnet run --project src/Roadwatch.Importer -- --month 2026-11 --authority 2114 --roads --postcodes --places --demo-route
//   dotnet run --project src/Roadwatch.Importer -- --month 2026-11 --list-authorities   (no database needed)
//
// Through the AppHost it's an explicit-start resource: press Start in the Aspire dashboard. Settings come from
// Import:* configuration (the AppHost sets them) or the switches above. Every step is safe to repeat.
// In production (ADR 0009) the VPS's crontab runs it inside the API container on the 2nd of each month:
//   docker exec <api> dotnet /importer/Roadwatch.Importer.dll --month previous --authority 2114 --cache /data/cache --delete-archive

using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Roadwatch.Core;
using Roadwatch.Core.StreetManager;
using Roadwatch.Data;
using Roadwatch.Importer;

// A bare flag needs a value for the configuration binder.
string[] flags = ["--list-authorities", "--roads", "--postcodes", "--places", "--demo-route", "--delete-archive"];
args = [.. args.Select(a => flags.Contains(a) ? a + "=true" : a)];
var builder = Host.CreateApplicationBuilder(args);
builder.Configuration.AddCommandLine(args, new Dictionary<string, string>
{
    ["--month"] = "Import:Month",
    ["--authority"] = "Import:Authority",
    ["--cache"] = "Import:CacheDir",
    ["--batch"] = "Import:BatchSize",
    ["--list-authorities"] = "Import:ListAuthorities",
    ["--roads"] = "Import:Roads",
    ["--postcodes"] = "Import:Postcodes",
    ["--places"] = "Import:Places",
    ["--osm-region"] = "Import:OsmRegion",
    ["--demo-route"] = "Import:DemoRoute",
    ["--delete-archive"] = "Import:DeleteArchive",
});
var opts = builder.Configuration.GetSection("Import").Get<ImportOptions>() ?? new ImportOptions();
builder.AddServiceDefaults();
if (!opts.ListAuthorities) builder.AddRoadwatchDb();

using var host = builder.Build();
await host.StartAsync();
var log = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Importer");
var ct = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;

// Not the resilient factory client: its default total timeout would kill a 1 GB download.
using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
http.DefaultRequestHeaders.UserAgent.ParseAdd("roadwatch-importer/1.0");
var cacheDir = Path.GetFullPath(opts.CacheDir);

if (!string.IsNullOrWhiteSpace(opts.Month) && !await ImportWorksAsync()) return 1;
if (opts.ListAuthorities) { await host.StopAsync(); return 0; }
if (opts.Roads) await ImportRoadsAsync();
if (opts.Postcodes) await ImportPostcodesAsync();
if (opts.Places) await ImportPlacesAsync();
if (opts.DemoRoute) await PlanDemoRouteAsync();
await host.StopAsync();
return 0;

async Task<bool> ImportWorksAsync()
{
    if (ArchiveMonth.Resolve(opts.Month, DateTimeOffset.UtcNow) is not { } month)
    {
        Log.BadMonth(log, opts.Month);
        return false;
    }
    var key = Archive.Key("permit", month.Year, month.Month);
    var path = await Download.EnsureCachedAsync(http, new Uri(Archive.BaseUri, key), Path.Combine(cacheDir, "archive", key), log, ct);
    void Progress(long n) => Log.MembersRead(log, n);

    if (opts.ListAuthorities)
    {
        var counts = Archive.Read(path, null, Progress)
            .GroupBy(e => (Code: Archive.AuthorityOf(e), Name: Archive.AuthorityNameOf(e)))
            .Select(g => (g.Key.Code, g.Key.Name, Count: g.Count()))
            .OrderByDescending(x => x.Count);
        foreach (var (code, name, count) in counts) Console.WriteLine($"{code,6}  {count,8:N0}  {name}");
        return true;
    }

    var sw = Stopwatch.StartNew();
    var total = new IngestResult(0, 0, 0);
    var skipped = 0;
    var batch = new List<IngestItem>(opts.BatchSize);

    async Task FlushAsync()
    {
        if (batch.Count == 0) return;
        await using var scope = host.Services.CreateAsyncScope();
        total += await scope.ServiceProvider.GetRequiredService<EventIngestor>().IngestAsync(batch, "archive", ct);
        batch.Clear();
    }

    var authority = string.IsNullOrWhiteSpace(opts.Authority) ? null : opts.Authority.Trim();
    foreach (var e in Archive.Read(path, authority, Progress))
    {
        if (!e.IsPermit) continue;
        try
        {
            batch.Add(new IngestItem(e, PermitSnapshot.From(e)));
        }
        catch (FormatException ex)
        {
            skipped++;
            Log.Skipped(log, e.EventReference, ex.Message);
            continue;
        }
        if (batch.Count >= opts.BatchSize) await FlushAsync();
    }
    await FlushAsync();

    Log.Imported(log, key, authority is null ? "all of England" : $"authority {authority}",
        total.Received, total.NewEvents, total.WorksChanged, skipped, sw.Elapsed.TotalSeconds);
    // Production keeps no archive once it's loaded (ADR 0009): the next month's run downloads its own.
    if (opts.DeleteArchive)
    {
        File.Delete(path);
        Log.ArchiveDeleted(log, path);
    }
    return true;
}

// Roads for every 100 km square within 5 km of loaded works. Squares already imported are skipped.
async Task ImportRoadsAsync()
{
    List<GridSquare> squares;
    await using (var scope = host.Services.CreateAsyncScope())
        squares = [.. (await scope.ServiceProvider.GetRequiredService<RoadImporter>().AreasWithWorksAsync(ct))
            .SelectMany(a => OsGrid.Squares(a.MinX - 5000, a.MinY - 5000, a.MaxX + 5000, a.MaxY + 5000))
            .Distinct()];
    if (squares.Count == 0)
    {
        Log.NoAreas(log);
        return;
    }

    var zip = await Download.EnsureCachedAsync(http, OpenRoads.GbShapefile, Path.Combine(cacheDir, "roads", OpenRoads.CacheName), log, ct);
    foreach (var square in squares)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var importer = scope.ServiceProvider.GetRequiredService<RoadImporter>();
        if (await importer.IsSquareDoneAsync(square.Name, ct))
        {
            Log.SquareLoaded(log, square.Name);
            continue;
        }

        var sw = Stopwatch.StartNew();
        var links = 0;
        if (OpenRoads.ExtractSquare(zip, square.Name) is { } shp) // null: all sea
            foreach (var chunk in OpenRoads.ReadLinks(shp).Chunk(opts.BatchSize))
                links += await importer.ImportAsync(chunk, ct);
        await importer.MarkSquareDoneAsync(square.Name, links, ct);
        Log.SquareImported(log, square.Name, links, sw.Elapsed.TotalSeconds);
    }
}

// Every postcode in GB, replacing the last release: a few seconds, and it lets anyone type a postcode anywhere (ADR 0010).
async Task ImportPostcodesAsync()
{
    var zip = await Download.EnsureCachedAsync(http, CodePointOpen.Gb, Path.Combine(cacheDir, "postcodes", CodePointOpen.CacheName), log, ct);
    var sw = Stopwatch.StartNew();
    await using var scope = host.Services.CreateAsyncScope();
    var loaded = await scope.ServiceProvider.GetRequiredService<Postcodes>().ReplaceAllAsync(CodePointOpen.Read(zip), ct);
    Log.PostcodesImported(log, loaded, sw.Elapsed.TotalSeconds);
}

// Every named place in GB from OS, and the shops, cafés and landmarks in the OpenStreetMap region, replacing the last
// import (ADR 0011). Minutes rather than seconds: England's extract is ~1.7 GB, read twice.
async Task ImportPlacesAsync()
{
    var names = await Download.EnsureCachedAsync(http, OpenNamesDownload.Gb, Path.Combine(cacheDir, "places", OpenNamesDownload.CacheName), log, ct);
    var osm = await Download.EnsureCachedAsync(http, OsmExtract.Url(opts.OsmRegion), Path.Combine(cacheDir, "places", OsmExtract.CacheName(opts.OsmRegion)), log, ct);
    var sw = Stopwatch.StartNew();
    int fromOs = 0, fromOsm = 0;
    var all = OpenNamesDownload.Read(names).Select(p => { fromOs++; return p; })
        .Concat(OsmExtract.Read(osm).Select(p => { fromOsm++; return p; }));
    await using var scope = host.Services.CreateAsyncScope();
    var loaded = await scope.ServiceProvider.GetRequiredService<Places>().ReplaceAllAsync(all, ct);
    Log.PlacesImported(log, loaded, fromOs, fromOsm, opts.OsmRegion, sw.Elapsed.TotalSeconds);
}

async Task PlanDemoRouteAsync()
{
    await using var scope = host.Services.CreateAsyncScope();
    try
    {
        var plan = await scope.ServiceProvider.GetRequiredService<Router>().PlanAsync(DemoRoute.Points, ct);
        await scope.ServiceProvider.GetRequiredService<RouteStore>().UpsertDemoAsync(DemoRoute.Token, DemoRoute.Name, DemoRoute.Points, plan, ct);
        Log.DemoPlanned(log, DemoRoute.Name, plan.LengthM / 1000, plan.Seconds / 60);
    }
    catch (RoutingException e)
    {
        Log.DemoSkipped(log, e.Message);
    }
}

internal sealed class ImportOptions
{
    /// <summary>Archive month, yyyy-MM, or "previous" (the month before the current UK month). Empty skips the works step.</summary>
    public string Month { get; set; } = "";
    /// <summary>Highway authority SWA code to keep (e.g. 2114 = Isle of Wight Council). Empty = all of England.</summary>
    public string? Authority { get; set; }
    /// <summary>Downloads are kept here: <c>archive/</c> for Street Manager, <c>roads/</c> for OS Open Roads, <c>postcodes/</c> for Code-Point Open, <c>places/</c> for OS Open Names and OpenStreetMap.</summary>
    public string CacheDir { get; set; } = ".data";
    public int BatchSize { get; set; } = 5000;
    public bool ListAuthorities { get; set; }
    public bool Roads { get; set; }
    /// <summary>OS Code-Point Open, for typing a postcode instead of clicking the map.</summary>
    public bool Postcodes { get; set; }
    /// <summary>OS Open Names and OpenStreetMap, for typing a place's name.</summary>
    public bool Places { get; set; }
    /// <summary>The Geofabrik extract to take OpenStreetMap places from. England, where the works are.</summary>
    public string OsmRegion { get; set; } = "europe/united-kingdom/england";
    public bool DemoRoute { get; set; }
    /// <summary>Delete the month's archive once it has been imported.</summary>
    public bool DeleteArchive { get; set; }
}
