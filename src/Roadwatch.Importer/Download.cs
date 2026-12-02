using Microsoft.Extensions.Logging;

namespace Roadwatch.Importer;

/// <summary>Big downloads, cached on disk so each is fetched once.</summary>
public static class Download
{
    /// <summary>
    /// Returns <paramref name="path"/>, downloading <paramref name="url"/> to it first if it isn't there yet. The file
    /// is written to a .part file and moved into place only when complete, so a cut-short download is never used.
    /// </summary>
    public static async Task<string> EnsureCachedAsync(HttpClient http, Uri url, string path, ILogger log, CancellationToken ct)
    {
        var name = Path.GetFileName(path);
        if (File.Exists(path))
        {
            var size = new FileInfo(path).Length;
            Log.UsingCached(log, path, size);
            return path;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        Log.Downloading(log, url);
        using var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        await using (var src = await res.Content.ReadAsStreamAsync(ct))
        await using (var dst = File.Create(part))
            await src.CopyToAsync(dst, ct);

        var expected = res.Content.Headers.ContentLength;
        var actual = new FileInfo(part).Length;
        if (expected is { } n && n != actual)
            throw new IOException($"Download of {name} was cut short: {actual:N0} of {n:N0} bytes.");
        File.Move(part, path, overwrite: true);
        Log.Saved(log, path, actual);
        return path;
    }
}
