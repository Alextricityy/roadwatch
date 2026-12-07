namespace Roadwatch.Core.Places;

/// <summary>
/// Which OpenStreetMap features are places worth searching for, and what to call them: named shops, cafés, pubs,
/// fast food, ferry terminals, stations, attractions, offices and the like. OS Open Names already has towns, streets
/// and most landmarks; this adds the businesses people actually drive to ("McDonald's", "Red Funnel").
/// </summary>
public static class OsmPlaces
{
    // The tags that make a feature a place, most telling first; the first one present names its kind.
    private static readonly string[] KindKeys =
        ["amenity", "shop", "tourism", "leisure", "healthcare", "office", "craft", "historic", "railway", "aeroway", "public_transport"];

    // Values of those keys that are places only in the narrowest sense: nobody plans a route to a named bench.
    private static readonly HashSet<string> Ignored =
    [
        "amenity=bench", "amenity=waste_basket", "amenity=vending_machine", "amenity=post_box", "amenity=parking_space",
        "amenity=grit_bin", "amenity=bicycle_parking", "amenity=motorcycle_parking", "amenity=parking_entrance",
        "amenity=telephone", "amenity=clock", "amenity=letter_box", "amenity=recycling", "amenity=waste_disposal",
        "amenity=drinking_water", "amenity=shelter", "amenity=hunting_stand", "amenity=loading_dock",
        "leisure=picnic_table", "leisure=firepit", "leisure=slipway", "leisure=pitch", "leisure=track",
        "leisure=swimming_pool", "leisure=garden", "tourism=information", "tourism=artwork", "tourism=viewpoint",
        "historic=memorial", "historic=wayside_cross", "historic=boundary_stone", "historic=milestone",
        "public_transport=platform", "public_transport=stop_position",
    ];

    // Only these railway and aeroway values are places; the rest are track, signals and runways.
    private static readonly HashSet<string> Transport = ["railway=station", "railway=halt", "aeroway=aerodrome", "aeroway=terminal"];

    // Other names a place is found by.
    private static readonly string[] AlsoKeys = ["brand", "operator", "short_name", "official_name", "alt_name", "name:en", "name:cy"];

    /// <summary>The kind of a car park, which search treats as second best to the place it's named after.</summary>
    public const string Parking = "Parking";

    /// <summary>
    /// A feature as a place, at <paramref name="lon"/>, <paramref name="lat"/>; null if it isn't one we keep. It needs a
    /// name (or a brand, for the many chain shops tagged with only that) and one of the place tags.
    /// </summary>
    public static GazetteerEntry? FromTags(IReadOnlyDictionary<string, string> tags, double lon, double lat)
    {
        var name = Value(tags, "name") ?? Value(tags, "brand");
        if (name is null) return null;
        if (KindOf(tags) is not { } kind) return null;

        var nameKey = PlaceText.Key(name);
        var also = AlsoKeys.Select(k => Value(tags, k)).OfType<string>()
            .DistinctBy(PlaceText.Key).Where(a => PlaceText.Key(a) != nameKey).ToList();
        return new GazetteerEntry(name, also.Count == 0 ? null : string.Join(" ", also), kind, Value(tags, "addr:city"), 1, lon, lat, 4326);
    }

    /// <summary>"Fast food" for amenity=fast_food; "Shop" for shop=yes; null if none of the place tags (that we keep) is there.</summary>
    public static string? KindOf(IReadOnlyDictionary<string, string> tags)
    {
        foreach (var key in KindKeys)
        {
            if (Value(tags, key) is not { } value) continue;
            var tag = $"{key}={value}";
            if (Ignored.Contains(tag)) return null;
            if (key is "railway" or "aeroway" && !Transport.Contains(tag)) continue;
            if (key == "public_transport" && value != "station") continue;
            if (key == "railway") return "Station";
            if (key == "aeroway") return value == "aerodrome" ? "Airport" : "Airport terminal";
            if (key == "public_transport") return "Station";
            return value is "yes" ? PlaceText.Sentence(key) : PlaceText.Sentence(value.Split(';')[0]);
        }
        return null;
    }

    /// <summary>The middle of a way: the average of its points, counting a closed way's repeated first point once.</summary>
    public static (double Lon, double Lat) Centre(IReadOnlyList<(double Lon, double Lat)> points)
    {
        var n = points.Count > 1 && points[0] == points[^1] ? points.Count - 1 : points.Count;
        double lon = 0, lat = 0;
        for (var i = 0; i < n; i++) { lon += points[i].Lon; lat += points[i].Lat; }
        return (Math.Round(lon / n, 7), Math.Round(lat / n, 7));
    }

    private static string? Value(IReadOnlyDictionary<string, string> tags, string key) =>
        tags.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
}
