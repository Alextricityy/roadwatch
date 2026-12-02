using Microsoft.Extensions.Logging;

namespace Roadwatch.Importer;

/// <summary>Source-generated log messages (no boxing or formatting unless the level is on).</summary>
internal static partial class Log
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Using cached {Key} ({Size:N0} bytes)")]
    public static partial void UsingCached(ILogger log, string key, long size);

    [LoggerMessage(Level = LogLevel.Information, Message = "Downloading {Url}")]
    public static partial void Downloading(ILogger log, Uri url);

    [LoggerMessage(Level = LogLevel.Information, Message = "Saved {Key} ({Size:N0} bytes)")]
    public static partial void Saved(ILogger log, string key, long size);

    [LoggerMessage(Level = LogLevel.Error, Message = "Import:Month must look like 2026-11, not '{Month}'.")]
    public static partial void BadMonth(ILogger log, string month);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Members:N0} members read")]
    public static partial void MembersRead(ILogger log, long members);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped event {EventReference}: {Reason}")]
    public static partial void Skipped(ILogger log, long eventReference, string reason);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Imported {Key} ({Scope}): {Received:N0} events, {NewEvents:N0} new, {WorksChanged:N0} works changed, {Skipped:N0} skipped, in {Seconds:N1}s")]
    public static partial void Imported(ILogger log, string key, string scope, int received, int newEvents, int worksChanged, int skipped, double seconds);
}
