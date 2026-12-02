using System.Text.Json;

namespace Roadwatch.Core.StreetManager;

/// <summary>
/// One Street Manager open data event, as it arrives from the live feed or the monthly archive (the same envelope in
/// both). <see cref="Json"/> keeps the original text so nothing is lost if DfT adds fields; only the properties
/// Roadwatch uses are read, because DfT says the format can change without notice.
/// </summary>
public sealed record StreetManagerEvent(
    long EventReference,
    string EventType,
    string ObjectType,
    string ObjectReference,
    DateTimeOffset EventTime,
    JsonElement ObjectData,
    string Json)
{
    public const string PermitObject = "PERMIT";

    public bool IsPermit => ObjectType == PermitObject;

    /// <exception cref="FormatException">The text isn't a Street Manager event.</exception>
    public static StreetManagerEvent Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            return new StreetManagerEvent(
                root.GetProperty("event_reference").GetInt64(),
                root.GetProperty("event_type").GetString() ?? throw new FormatException("event_type is null"),
                root.GetProperty("object_type").GetString() ?? throw new FormatException("object_type is null"),
                root.GetProperty("object_reference").GetString() ?? throw new FormatException("object_reference is null"),
                root.GetProperty("event_time").GetDateTimeOffset().ToUniversalTime(),
                root.GetProperty("object_data").Clone(),
                json);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new FormatException($"Not a Street Manager event: {e.Message}", e);
        }
    }
}
