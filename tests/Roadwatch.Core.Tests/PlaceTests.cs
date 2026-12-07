using Roadwatch.Core.Places;

namespace Roadwatch.Core.Tests;

public sealed class PlaceTests
{
    [Theory]
    [InlineData("McDonald's", "mcdonalds")]
    [InlineData("mcdonalds", "mcdonalds")]
    [InlineData("St Mary’s Hospital", "st marys hospital")]
    [InlineData("  Red   Funnel  ", "red funnel")]
    [InlineData("Ynys Môn", "ynys mon")]
    [InlineData("Marks & Spencer", "marks and spencer")]
    [InlineData("Ryde Lawn Tennis & Croquet Club", "ryde lawn tennis and croquet club")]
    [InlineData("Southampton - East Cowes", "southampton east cowes")]
    [InlineData("A3054", "a3054")]
    [InlineData("", "")]
    [InlineData("!?", "")]
    public void Names_and_queries_become_the_same_search_text(string text, string key) => Assert.Equal(key, PlaceText.Key(text));

    [Fact]
    public void Search_text_has_the_name_then_the_other_names_with_a_space_in_front() =>
        Assert.Equal(" steam red funnel", PlaceText.Search("Steam", "Red Funnel"));

    [Fact]
    public void Reads_OS_Open_Names_lines()
    {
        var places = Fixture.OpenNamesSample();

        Assert.Equal(10, places.Count); // the postcode line is skipped
        Assert.DoesNotContain(places, p => p.Name == "PO30 1AE");

        var newportIow = Assert.Single(places, p => p.Name == "Newport" && p.Kind == "Town");
        Assert.Equal(new GazetteerEntry("Newport", null, "Town", "Isle of Wight", 30, 449979, 89192, Bng.Srid), newportIow);
    }

    [Fact]
    public void A_place_with_an_English_name_shows_it_and_is_found_by_both()
    {
        // OS lists Newport in Wales as "Casnewydd" (cym), "Newport" (eng).
        var newport = Assert.Single(Fixture.OpenNamesSample(), p => p.Kind == "City" && p.Locality == "Casnewydd - Newport");

        Assert.Equal("Newport", newport.Name);
        Assert.Equal("Casnewydd", newport.Also);
        Assert.Equal(100, newport.Weight);
    }

    [Fact]
    public void Roads_are_roads_in_their_town()
    {
        var roads = Fixture.OpenNamesSample().Where(p => p.Name == "Newport Road").ToList();

        Assert.Equal(2, roads.Count); // the whole road and a section of it
        Assert.All(roads, r => Assert.Equal(("Road", "Cowes", (short)1), (r.Kind, r.Locality, r.Weight)));
    }

    [Fact]
    public void A_quoted_field_with_commas_is_one_field()
    {
        var college = Assert.Single(Fixture.OpenNamesSample(), p => p.Name == "Medina College");

        Assert.Equal("Further education", college.Kind); // "Further Education,Secondary Education"
        Assert.Equal("Newport", college.Locality);
    }

    [Theory]
    [InlineData("a,\"b, c\",d", new[] { "a", "b, c", "d" })]
    [InlineData("a,,", new[] { "a", "", "" })]
    [InlineData("\"say \"\"hi\"\"\",x", new[] { "say \"hi\"", "x" })]
    [InlineData("", new[] { "" })]
    public void Splits_CSV(string line, string[] fields) => Assert.Equal(fields, Csv.Split(line));

    [Fact]
    public void Keeps_named_businesses_and_landmarks_from_OpenStreetMap()
    {
        var kept = Fixture.Osm()
            .Select(e => (e.Id, Place: OsmPlaces.FromTags(e.Tags, e.Points[0].Lon, e.Points[0].Lat)))
            .Where(x => x.Place is not null).Select(x => x.Id).ToHashSet();

        Assert.Equal(new HashSet<long> { 1310467094, 1462164746, 1770872931, 8350242500, 14211415937, 115327569, 43838183, 30914400, 3367404 }, kept);
        // Left out: a bus stop called "Red Funnel Terminal", and the terminal's marshalling yard (land use, not a place).
    }

    [Fact]
    public void A_chain_shop_is_found_by_its_brand_and_operator()
    {
        var newport = Fixture.Osm().Single(e => e.Id == 1462164746);

        var place = OsmPlaces.FromTags(newport.Tags, -1.2952895, 50.698706);

        Assert.Equal(new GazetteerEntry("McDonald's", "South Coast Food Ltd", "Fast food", "Newport", 1, -1.2952895, 50.698706, 4326), place);
    }

    [Fact]
    public void A_place_run_by_Red_Funnel_is_found_by_Red_Funnel()
    {
        var steam = Fixture.Osm().Single(e => e.Id == 1770872931);

        var place = OsmPlaces.FromTags(steam.Tags, 0, 0);

        Assert.Equal(("Steam", "Red Funnel", "Cafe"), (place!.Name, place.Also, place.Kind));
        Assert.Null(place.Locality); // no address: a search names the nearest town
    }

    [Fact]
    public void A_building_is_placed_at_its_middle()
    {
        var ryde = Fixture.Osm().Single(e => e.Id == 115327569);

        var (lon, lat) = OsmPlaces.Centre(ryde.Points);

        // The McDonald's on Brading Road, Ryde: its outline's points average to here.
        Assert.InRange(lon, ryde.Points.Min(p => p.Lon), ryde.Points.Max(p => p.Lon));
        Assert.InRange(lat, ryde.Points.Min(p => p.Lat), ryde.Points.Max(p => p.Lat));
        Assert.Equal(ryde.Points[0], ryde.Points[^1]); // a closed way, whose first point is counted once
        var once = ryde.Points.Skip(1).ToList();
        Assert.Equal(Math.Round(once.Average(p => p.Lon), 7), lon);
        Assert.Equal(Math.Round(once.Average(p => p.Lat), 7), lat);
    }

    [Theory]
    [InlineData("amenity", "ferry_terminal", "Ferry terminal")]
    [InlineData("shop", "yes", "Shop")]
    [InlineData("shop", "supermarket", "Supermarket")]
    [InlineData("railway", "station", "Station")]
    [InlineData("aeroway", "aerodrome", "Airport")]
    [InlineData("tourism", "attraction", "Attraction")]
    public void Kinds_read_as_words(string key, string value, string kind) =>
        Assert.Equal(kind, OsmPlaces.KindOf(new Dictionary<string, string> { [key] = value }));

    [Theory]
    [InlineData("amenity", "bench")]
    [InlineData("railway", "signal")]
    [InlineData("highway", "bus_stop")]
    [InlineData("public_transport", "platform")]
    public void Street_furniture_isnt_a_place(string key, string value) =>
        Assert.Null(OsmPlaces.KindOf(new Dictionary<string, string> { [key] = value }));
}
