using System.Globalization;
using System.Text.Json;
using NetTopologySuite.Geometries;

namespace Roadwatch.Core.StreetManager;

/// <summary>
/// The state of one piece of works as described by a single permit event. Every permit event carries the whole
/// permit, so the current state of a work is simply its latest snapshot (see ADR 0004).
/// Codes are DfT's stable "_ref" values (e.g. <c>road_closure</c>), not the display text.
/// </summary>
public sealed record PermitSnapshot
{
    public required string WorkReference { get; init; }
    public string? PermitReference { get; init; }
    public required string HighwayAuthority { get; init; }
    public required string HighwayAuthoritySwaCode { get; init; }
    public string? Promoter { get; init; }
    public string? PromoterSwaCode { get; init; }
    public string? StreetName { get; init; }
    public string? Town { get; init; }
    public string? AreaName { get; init; }
    public string? Usrn { get; init; }
    /// <summary>National Street Gazetteer road category, 0–10.</summary>
    public int? RoadCategory { get; init; }
    public string? WorkCategory { get; init; }
    public string? TrafficManagement { get; init; }
    public string? CurrentTrafficManagement { get; init; }
    public string? WorkStatus { get; init; }
    public string? PermitStatus { get; init; }
    public DateTimeOffset? PlannedStart { get; init; }
    /// <summary>Exclusive end of the planned window.</summary>
    public DateTimeOffset? PlannedEnd { get; init; }
    public DateTimeOffset? ActualStart { get; init; }
    public DateTimeOffset? ActualEnd { get; init; }
    /// <summary>Point, line or polygon in British National Grid (EPSG:27700), or null if missing or unreadable.</summary>
    public Geometry? Location { get; init; }
    public required long EventReference { get; init; }
    public required DateTimeOffset EventTime { get; init; }

    /// <summary>How the works affect traffic now: the current traffic management if reported, else the planned one.</summary>
    public Impact Impact => ImpactRating.Of(CurrentTrafficManagement ?? TrafficManagement);

    /// <exception cref="FormatException">Not a permit event, or a required field is missing.</exception>
    public static PermitSnapshot From(StreetManagerEvent e)
    {
        if (!e.IsPermit) throw new FormatException($"Event {e.EventReference} is a {e.ObjectType}, not a permit.");
        var d = e.ObjectData;
        var (start, end) = PlannedWindow.From(
            Date(d, "proposed_start_date"), Date(d, "proposed_start_time"),
            Date(d, "proposed_end_date"), Date(d, "proposed_end_time"));

        return new PermitSnapshot
        {
            WorkReference = Required(d, "work_reference_number", e),
            PermitReference = Text(d, "permit_reference_number"),
            HighwayAuthority = Required(d, "highway_authority", e),
            HighwayAuthoritySwaCode = Required(d, "highway_authority_swa_code", e),
            Promoter = Text(d, "promoter_organisation"),
            PromoterSwaCode = Text(d, "promoter_swa_code"),
            StreetName = Text(d, "street_name"),
            Town = Text(d, "town"),
            AreaName = Text(d, "area_name"),
            Usrn = Text(d, "usrn"),
            RoadCategory = int.TryParse(Text(d, "road_category"), NumberStyles.None, CultureInfo.InvariantCulture, out var rc) ? rc : null,
            WorkCategory = Text(d, "work_category_ref"),
            TrafficManagement = Text(d, "traffic_management_type_ref"),
            CurrentTrafficManagement = Text(d, "current_traffic_management_type_ref"),
            WorkStatus = Text(d, "work_status_ref"),
            PermitStatus = Text(d, "permit_status"),
            PlannedStart = start,
            PlannedEnd = end,
            ActualStart = Date(d, "actual_start_date_time"),
            ActualEnd = Date(d, "actual_end_date_time"),
            Location = Bng.ReadWkt(Text(d, "works_location_coordinates")),
            EventReference = e.EventReference,
            EventTime = e.EventTime,
        };
    }

    /// <summary>A string property, with empty strings treated as missing (the feed uses both).</summary>
    private static string? Text(JsonElement d, string name) =>
        d.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s.Trim() : null;

    private static string Required(JsonElement d, string name, StreetManagerEvent e) =>
        Text(d, name) ?? throw new FormatException($"Permit event {e.EventReference} has no {name}.");

    private static DateTimeOffset? Date(JsonElement d, string name) =>
        Text(d, name) is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)
            ? t.ToUniversalTime()
            : null;
}
