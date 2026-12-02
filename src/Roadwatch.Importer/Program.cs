// Loads one month of the Street Manager archive.
//
//   dotnet run --project src/Roadwatch.Importer -- --month 2026-11 --authority 2114
//   dotnet run --project src/Roadwatch.Importer -- --month 2026-11 --list-authorities   (no database needed)
//
// Through the AppHost it's an explicit-start resource: press Start in the Aspire dashboard. Settings come from
// Import:* configuration (the AppHost sets them) or the switches above. Only permit events are imported for now.

using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Roadwatch.Core.StreetManager;
using Roadwatch.Data;
using Roadwatch.Importer;

// A bare flag needs a value for the configuration binder.
args = [.. args.Select(a => a == "--list-authorities" ? "--list-authorities=true" : a)];
var builder = Host.CreateApplicationBuilder(args);
builder.Configuration.AddCommandLine(args, new Dictionary<string, string>
{
    ["--month"] = "Import:Month",
    ["--authority"] = "Import:Authority",
    ["--cache"] = "Import:CacheDir",
    ["--batch"] = "Import:BatchSize",
    ["--list-authorities"] = "Import:ListAuthorities",
});
var opts = builder.Configuration.GetSection("Import").Get<ImportOptions>() ?? new ImportOptions();
builder.AddServiceDefaults();
if (!opts.ListAuthorities) builder.AddRoadwatchDb();

using var host = builder.Build();
await host.StartAsync();
var log = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Importer");
var ct = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;

if (!DateOnly.TryParseExact(opts.Month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month))
{
    Log.BadMonth(log, opts.Month);
    return 1;
}

// Not the resilient factory client: its default total timeout would kill a 1 GB download.
using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
http.DefaultRequestHeaders.UserAgent.ParseAdd("roadwatch-importer/1.0");
var key = Archive.Key("permit", month.Year, month.Month);
var path = await Archive.EnsureCachedAsync(http, Path.GetFullPath(opts.CacheDir), key, log, ct);
void Progress(long n) => Log.MembersRead(log, n);

if (opts.ListAuthorities)
{
    var counts = Archive.Read(path, null, Progress)
        .GroupBy(e => (Code: Archive.AuthorityOf(e), Name: Archive.AuthorityNameOf(e)))
        .Select(g => (g.Key.Code, g.Key.Name, Count: g.Count()))
        .OrderByDescending(x => x.Count);
    foreach (var (code, name, count) in counts) Console.WriteLine($"{code,6}  {count,8:N0}  {name}");
    await host.StopAsync();
    return 0;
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

foreach (var e in Archive.Read(path, string.IsNullOrWhiteSpace(opts.Authority) ? null : opts.Authority.Trim(), Progress))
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

Log.Imported(log, key, string.IsNullOrWhiteSpace(opts.Authority) ? "all of England" : $"authority {opts.Authority}",
    total.Received, total.NewEvents, total.WorksChanged, skipped, sw.Elapsed.TotalSeconds);
await host.StopAsync();
return 0;

internal sealed class ImportOptions
{
    /// <summary>Archive month, yyyy-MM.</summary>
    public string Month { get; set; } = "";
    /// <summary>Highway authority SWA code to keep (e.g. 2114 = Isle of Wight Council). Empty = all of England.</summary>
    public string? Authority { get; set; }
    public string CacheDir { get; set; } = ".data/archive";
    public int BatchSize { get; set; } = 5000;
    public bool ListAuthorities { get; set; }
}
