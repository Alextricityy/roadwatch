using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Logging;
using Roadwatch.Core.StreetManager;

namespace Roadwatch.Importer;

/// <summary>
/// DfT's public archive of every open data event: <c>{topic}/{yyyy}/{mm}.zip</c>, one JSON event per member, each
/// month published on the 1st of the next. No registration needed. A permit month is about 1 GB and a million events.
/// </summary>
public static class Archive
{
    public static readonly Uri BaseUri = new("https://opendata.manage-roadworks.service.gov.uk/");

    public static string Key(string topic, int year, int month) => $"{topic}/{year:D4}/{month:D2}.zip";

    /// <summary>Returns the cached file, downloading it first if it isn't there yet (to a .part file, then moved).</summary>
    public static async Task<string> EnsureCachedAsync(HttpClient http, string cacheDir, string key, ILogger log, CancellationToken ct)
    {
        var path = Path.Combine(cacheDir, key.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(path))
        {
            var size = new FileInfo(path).Length;
            Log.UsingCached(log, key, size);
            return path;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        var url = new Uri(BaseUri, key);
        Log.Downloading(log, url);
        using var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        await using (var src = await res.Content.ReadAsStreamAsync(ct))
        await using (var dst = File.Create(part))
            await src.CopyToAsync(dst, ct);

        var expected = res.Content.Headers.ContentLength;
        var actual = new FileInfo(part).Length;
        if (expected is { } n && n != actual)
            throw new IOException($"Download of {key} was cut short: {actual:N0} of {n:N0} bytes.");
        File.Move(part, path, overwrite: true);
        Log.Saved(log, key, actual);
        return path;
    }

    /// <summary>
    /// Every event in an archive zip, in member order, optionally only those for one highway authority. Members are
    /// read one at a time, so memory stays flat apart from the zip's own index (large: a permit month has ~1M members).
    /// </summary>
    public static IEnumerable<StreetManagerEvent> Read(string path, string? authoritySwaCode, Action<long>? progress = null)
    {
        using var zip = ZipFile.OpenRead(path);
        var quoted = authoritySwaCode is null ? null : $"\"{authoritySwaCode}\"";
        long seen = 0;
        foreach (var entry in zip.Entries)
        {
            if (++seen % 100_000 == 0) progress?.Invoke(seen);
            if (!entry.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;

            string json;
            using (var s = entry.Open())
            using (var reader = new StreamReader(s, Encoding.UTF8))
                json = reader.ReadToEnd();

            // Cheap text check first: most of a month belongs to other authorities. The exact check follows the parse.
            if (quoted is not null && !json.Contains(quoted, StringComparison.Ordinal)) continue;

            var e = StreetManagerEvent.Parse(json);
            if (authoritySwaCode is not null && AuthorityOf(e) != authoritySwaCode) continue;
            yield return e;
        }
        progress?.Invoke(seen);
    }

    public static string? AuthorityOf(StreetManagerEvent e) =>
        e.ObjectData.TryGetProperty("highway_authority_swa_code", out var v) ? v.GetString() : null;

    public static string? AuthorityNameOf(StreetManagerEvent e) =>
        e.ObjectData.TryGetProperty("highway_authority", out var v) ? v.GetString() : null;
}
