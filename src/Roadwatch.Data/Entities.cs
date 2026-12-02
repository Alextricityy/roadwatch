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
