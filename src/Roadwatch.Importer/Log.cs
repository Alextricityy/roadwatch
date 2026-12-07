using Microsoft.Extensions.Logging;

namespace Roadwatch.Importer;

/// <summary>Source-generated log messages (no boxing or formatting unless the level is on).</summary>
internal static partial class Log
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Using cached {Path} ({Size:N0} bytes)")]
    public static partial void UsingCached(ILogger log, string path, long size);

    [LoggerMessage(Level = LogLevel.Information, Message = "Downloading {Url}")]
    public static partial void Downloading(ILogger log, Uri url);

    [LoggerMessage(Level = LogLevel.Information, Message = "Saved {Path} ({Size:N0} bytes)")]
    public static partial void Saved(ILogger log, string path, long size);

    [LoggerMessage(Level = LogLevel.Error, Message = "Import:Month must look like 2026-11 or be 'previous', not '{Month}'.")]
    public static partial void BadMonth(ILogger log, string month);

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted {Path} now that it's imported")]
    public static partial void ArchiveDeleted(ILogger log, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Members:N0} members read")]
    public static partial void MembersRead(ILogger log, long members);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped event {EventReference}: {Reason}")]
    public static partial void Skipped(ILogger log, long eventReference, string reason);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Imported {Key} ({Scope}): {Received:N0} events, {NewEvents:N0} new, {WorksChanged:N0} works changed, {Skipped:N0} skipped, in {Seconds:N1}s")]
    public static partial void Imported(ILogger log, string key, string scope, int received, int newEvents, int worksChanged, int skipped, double seconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No works are loaded yet, so there are no areas to import roads for. Import a month first.")]
    public static partial void NoAreas(ILogger log);

    [LoggerMessage(Level = LogLevel.Information, Message = "Roads for square {Square} are already loaded")]
    public static partial void SquareLoaded(ILogger log, string square);

    [LoggerMessage(Level = LogLevel.Information, Message = "Imported roads for square {Square}: {Links:N0} links in {Seconds:N1}s")]
    public static partial void SquareImported(ILogger log, string square, int links, double seconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "Imported {Postcodes:N0} postcodes in {Seconds:N1}s")]
    public static partial void PostcodesImported(ILogger log, int postcodes, double seconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "Imported {Places:N0} places ({OsPlaces:N0} from OS Open Names, {OsmPlaces:N0} from OpenStreetMap {Region}) in {Seconds:N1}s")]
    public static partial void PlacesImported(ILogger log, int places, int osPlaces, int osmPlaces, string region, double seconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "Planned the demo route '{Name}': {Km:N1} km, about {Minutes:N0} minutes")]
    public static partial void DemoPlanned(ILogger log, string name, double km, double minutes);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped the demo route: {Reason}")]
    public static partial void DemoSkipped(ILogger log, string reason);
}
