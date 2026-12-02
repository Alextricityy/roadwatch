using Roadwatch.Core.StreetManager;
using static Roadwatch.Core.Tests.Fixture;

namespace Roadwatch.Core.Tests;

public class StreetManagerEventTests
{
    [Fact]
    public void Reads_the_envelope()
    {
        var e = Event(WorkStart);

        Assert.Equal(168382421, e.EventReference);
        Assert.Equal("WORK_START", e.EventType);
        Assert.True(e.IsPermit);
        Assert.Equal("RF102BT0501000034598-02", e.ObjectReference);
        Assert.Equal(Utc("2026-11-04T08:02:27.345Z"), e.EventTime);
        Assert.Equal(TimeSpan.Zero, e.EventTime.Offset);
    }

    [Fact]
    public void Keeps_the_original_text()
    {
        var text = Text(WorkStart);
        Assert.Equal(text, StreetManagerEvent.Parse(text).Json);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"event_reference": "x"}""")]
    [InlineData("[]")]
    public void Rejects_anything_that_is_not_an_event(string text) =>
        Assert.Throws<FormatException>(() => StreetManagerEvent.Parse(text));
}
