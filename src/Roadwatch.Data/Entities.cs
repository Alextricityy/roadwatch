using NetTopologySuite.Geometries;

namespace Roadwatch.Data;

/// <summary>
/// Every event ever received, verbatim. The works table can always be rebuilt from this (ADR 0004).
/// Keyed by DfT's event reference, so receiving the same event twice is a no-op.
/// </summary>
public sealed class StoredEvent
{
    public long EventReference { get; set; }
    public required string EventType { get; set; }
    public required string ObjectType { get; set; }
    public required string ObjectReference { get; set; }
    public string? WorkReference { get; set; }
    public DateTimeOffset EventTime { get; set; }
    /// <summary>The event exactly as received (jsonb).</summary>
    public required string Payload { get; set; }
    /// <summary><c>archive</c> or <c>live</c>.</summary>
    public required string Source { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
}

/// <summary>The current state of one piece of works: the latest permit snapshot for its work reference.</summary>
public sealed class Work
{
    public required string WorkReference { get; set; }
    public string? PermitReference { get; set; }
    public required string HighwayAuthority { get; set; }
    public required string HighwayAuthoritySwaCode { get; set; }
    public string? Promoter { get; set; }
    public string? PromoterSwaCode { get; set; }
    public string? StreetName { get; set; }
    public string? Town { get; set; }
    public string? AreaName { get; set; }
    public string? Usrn { get; set; }
    public int? RoadCategory { get; set; }
    public string? WorkCategory { get; set; }
    public string? TrafficManagement { get; set; }
    public string? CurrentTrafficManagement { get; set; }
    public string? WorkStatus { get; set; }
    public string? PermitStatus { get; set; }
    /// <summary>Stored so queries can sort and filter by it; derived from the traffic management type.</summary>
    public int Impact { get; set; }
    public DateTimeOffset? PlannedStart { get; set; }
    public DateTimeOffset? PlannedEnd { get; set; }
    public DateTimeOffset? ActualStart { get; set; }
    public DateTimeOffset? ActualEnd { get; set; }
    /// <summary>British National Grid (EPSG:27700).</summary>
    public Geometry? Location { get; set; }
    public long LastEventReference { get; set; }
    public DateTimeOffset LastEventTime { get; set; }
}

/// <summary>
/// What a work was doing to the road from one moment: one row per permit event, so a work's impact on any day can be
/// worked out (the latest row is not enough; a closure that reopens on Fridays changes from day to day).
/// Keyed by event reference like <see cref="StoredEvent"/>, so it is also idempotent and order-independent.
/// </summary>
public sealed class WorkState
{
    public long EventReference { get; set; }
    public required string WorkReference { get; set; }
    /// <summary>When DfT recorded the event. Changes are taken to apply from then.</summary>
    public DateTimeOffset EffectiveFrom { get; set; }
    public string? TrafficManagement { get; set; }
    public int Impact { get; set; }
}

/// <summary>A junction or road end from OS Open Roads, numbered for pgRouting.</summary>
public sealed class RoadNode
{
    public long Id { get; set; }
    /// <summary>The OS identifier, so re-importing a tile updates rather than duplicates.</summary>
    public required string OsId { get; set; }
    /// <summary>British National Grid.</summary>
    public required Point Location { get; set; }
}

/// <summary>A stretch of road between two nodes: an edge in the routing graph.</summary>
public sealed class RoadLink
{
    public long Id { get; set; }
    public required string OsId { get; set; }
    public long Source { get; set; }
    public long Target { get; set; }
    public double LengthM { get; set; }
    /// <summary>Seconds to drive it (<see cref="Roadwatch.Core.Roads.RoadCost"/>); negative means never route on it.</summary>
    public double Cost { get; set; }
    public string? Function { get; set; }
    public string? FormOfWay { get; set; }
    public string? Name { get; set; }
    public string? RoadNumber { get; set; }
    /// <summary>British National Grid.</summary>
    public required LineString Geometry { get; set; }
}

/// <summary>
/// A saved route. There are no accounts: the route belongs to whoever holds its secret link, and only the link's
/// hash is stored (<see cref="Roadwatch.Core.Routes.RouteToken"/>).
/// </summary>
public sealed class SavedRoute
{
    public Guid Id { get; set; }
    public required byte[] TokenHash { get; set; }
    public string? Name { get; set; }
    /// <summary>The points the route was drawn through, as [[lon, lat], …] (jsonb), so it can be redrawn.</summary>
    public required string Waypoints { get; set; }
    /// <summary>The planned route along roads, British National Grid.</summary>
    public required LineString Line { get; set; }
    /// <summary>The line buffered by <see cref="BufferM"/>: works touching this are on the route.</summary>
    public required Geometry Corridor { get; set; }
    public int BufferM { get; set; }
    public double LengthM { get; set; }
    /// <summary>Estimated driving time in seconds, from typical speeds.</summary>
    public double DurationS { get; set; }
    /// <summary>The public demo route: its link is published, so it can't be deleted.</summary>
    public bool IsDemo { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastViewedAt { get; set; }
}

/// <summary>A postcode's centre, from OS Code-Point Open, so typed postcodes are found without a third party (ADR 0010).</summary>
public sealed class PostcodeLocation
{
    /// <summary>Upper case with one space before the inward code: "PO30 1AE" (<see cref="Roadwatch.Core.Postcodes.Postcode"/>).</summary>
    public required string Postcode { get; set; }
    /// <summary>British National Grid.</summary>
    public required Point Location { get; set; }
}

/// <summary>
/// A named place to search for (ADR 0011): a town, street or landmark from OS Open Names, or a business from
/// OpenStreetMap. Replaced whole by each import, so it has no identity beyond the row.
/// </summary>
public sealed class Place
{
    public long Id { get; set; }
    /// <summary>As shown: "McDonald's".</summary>
    public required string Name { get; set; }
    /// <summary>The name as search text (<see cref="Roadwatch.Core.Places.PlaceText.Key"/>): "mcdonalds".</summary>
    public required string NameKey { get; set; }
    /// <summary>A space, the name's key, then the other words it's found by (brand, operator, other-language name).</summary>
    public required string Search { get; set; }
    /// <summary>What it is, for a person: "Town", "Road", "Fast food".</summary>
    public required string Kind { get; set; }
    /// <summary>The town or county it's in, if the source says. Otherwise a search names the nearest settlement.</summary>
    public string? Locality { get; set; }
    /// <summary>How far a search reaches for it (a divisor of its distance); above 1 only for settlements.</summary>
    public short Weight { get; set; }
    /// <summary>British National Grid.</summary>
    public required Point Location { get; set; }
}

/// <summary>A 100 km OS grid square whose roads have been imported, so the importer knows what's done.</summary>
public sealed class RoadSquare
{
    /// <summary>Grid letters, e.g. "SZ".</summary>
    public required string Name { get; set; }
    public int Links { get; set; }
    public DateTimeOffset ImportedAt { get; set; }
}
