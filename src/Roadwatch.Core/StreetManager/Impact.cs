namespace Roadwatch.Core.StreetManager;

/// <summary>How much a piece of works gets in a driver's way, from DfT's traffic management types.</summary>
public enum Impact
{
    Unknown = 0,
    /// <summary>Off the carriageway (footway, verge).</summary>
    None = 1,
    /// <summary>Some carriageway incursion, give and take, priority working: slows you down.</summary>
    Low = 2,
    /// <summary>Signals, stop/go boards, convoys: expect to queue.</summary>
    Medium = 3,
    /// <summary>Lane closure or contra-flow.</summary>
    High = 4,
    /// <summary>Road closed: find another way.</summary>
    Closure = 5,
}

public static class ImpactRating
{
    /// <param name="trafficManagementRef">A DfT <c>traffic_management_type_ref</c> value, e.g. <c>two_way_signals</c>.</param>
    public static Impact Of(string? trafficManagementRef) => trafficManagementRef switch
    {
        "road_closure" => Impact.Closure,
        "lane_closure" or "contra_flow" => Impact.High,
        "multi_way_signals" or "two_way_signals" or "stop_go_boards" or "convoy_workings" => Impact.Medium,
        "temp_obstruction_15_minute_delay" or "priority_working" or "give_and_take" or "some_carriageway_incursion" => Impact.Low,
        "no_carriageway_incursion" => Impact.None,
        _ => Impact.Unknown,
    };
}
