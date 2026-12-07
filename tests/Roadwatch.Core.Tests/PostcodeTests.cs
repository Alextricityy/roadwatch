using Roadwatch.Core.Postcodes;

namespace Roadwatch.Core.Tests;

public sealed class PostcodeTests
{
    [Theory]
    [InlineData("PO30 1AE", "PO30 1AE")]
    [InlineData("po30 1ae", "PO30 1AE")]
    [InlineData("PO301AE", "PO30 1AE")]
    [InlineData("  PO30   1AE ", "PO30 1AE")]
    [InlineData("B1 1AY", "B1 1AY")]
    [InlineData("b11ay", "B1 1AY")]
    [InlineData("SW1A 1AA", "SW1A 1AA")]
    [InlineData("W1A 0AX", "W1A 0AX")]
    public void Typed_postcodes_take_one_form(string typed, string expected) =>
        Assert.Equal(expected, Postcode.Normalise(typed));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("PO30")]
    [InlineData("Newport")]
    [InlineData("PO30 1A")]
    [InlineData("1PO 1AE")]
    [InlineData("PO30 1AEE")]
    [InlineData("P O 3 0 1 A E . . . . . .")]
    public void Anything_else_is_not_a_postcode(string? typed) => Assert.Null(Postcode.Normalise(typed));

    [Fact]
    public void Reads_Code_Point_Open_lines()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "codepoint-sample.csv"));
        var points = lines.Select(Postcode.ParseCodePointLine).OfType<PostcodePoint>().ToList();

        Assert.Equal(5, points.Count); // AB43 1AJ has no location
        Assert.Contains(new PostcodePoint("PO38 3HN", 452719, 81971), points);
        Assert.Contains(new PostcodePoint("B1 1AY", 406523, 286448), points);
        Assert.DoesNotContain(points, p => p.Postcode == "AB43 1AJ");
    }

    [Theory]
    [InlineData("")]
    [InlineData("Postcode,Positional_quality_indicator,Eastings,Northings")]
    [InlineData("\"PO38 3HN\",10,east,81971")]
    public void Skips_lines_that_arent_postcodes(string line) => Assert.Null(Postcode.ParseCodePointLine(line));
}
