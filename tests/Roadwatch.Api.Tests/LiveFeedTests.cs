using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Roadwatch.Api;
using Roadwatch.Core.Tests;
using Roadwatch.Data;
using Roadwatch.Data.Tests;

namespace Roadwatch.Api.Tests;

/// <summary>
/// The live feed endpoint end to end (ADR 0012): SNS's signing certificate and subscribe link are served by a stand-in
/// for SNS, and messages are signed with that certificate's key.
/// </summary>
[Collection(nameof(PostGisGroup))]
public sealed class LiveFeedTests(PostGis pg) : IAsyncLifetime
{
    private const string Url = "/api/feed/street-manager";
    private const string Work = "LQ00214733474";
    private const string WorkStop = "stop-169613352.json";
    private const long WorkStopReference = 169613352;

    private readonly SnsSigner _sns = new();
    private readonly FakeSns _fake = new();
    private ApiFactory _app = null!;
    private HttpClient _http = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await pg.ResetAsync();
        await using (var db = pg.NewDb())
            await new EventIngestor(db).IngestAsync([PostGis.Item("polygon-169389567.json")], "archive", Ct);
        _fake.Serve(SnsSigner.CertUrl, _sns.CertificatePem);
        _fake.Serve(SnsSigner.SubscribeUrl, "<ConfirmSubscriptionResponse/>");
        Start();
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
        _sns.Dispose();
    }

    [Fact]
    public async Task A_signed_permit_event_is_stored_as_live()
    {
        using var res = await PostAsync(_sns.Notification(Fixture(WorkStop)));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        await using var db = pg.NewDb();
        var e = await db.Events.SingleAsync(x => x.EventReference == WorkStopReference, Ct);
        Assert.Equal("live", e.Source);
        Assert.Equal(WorkStopReference, (await db.Works.SingleAsync(w => w.WorkReference == Work, Ct)).LastEventReference);
    }

    [Fact]
    public async Task The_same_event_twice_is_stored_once()
    {
        using var first = await PostAsync(_sns.Notification(Fixture(WorkStop)));
        using var again = await PostAsync(_sns.Notification(Fixture(WorkStop)));

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        await using var db = pg.NewDb();
        Assert.Equal(2, await db.Events.CountAsync(Ct));
    }

    [Fact]
    public async Task The_certificate_is_fetched_once()
    {
        using var first = await PostAsync(_sns.Notification(Fixture(WorkStop)));
        using var again = await PostAsync(_sns.Notification(Fixture(WorkStop)));

        Assert.Equal(1, _fake.Requests(SnsSigner.CertUrl));
    }

    [Fact]
    public async Task A_changed_message_is_refused()
    {
        var json = JsonNode.Parse(_sns.Notification(Fixture(WorkStop)))!;
        json["Message"] = Fixture("lifecycle-170450629-current_traffic_management_updated.json");

        using var res = await PostAsync(json.ToJsonString());

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        await AssertOnlyTheArchiveEventAsync();
    }

    [Fact]
    public async Task A_certificate_from_anywhere_but_SNS_is_never_fetched()
    {
        var elsewhere = new Uri("https://sns.eu-west-2.amazonaws.com.example.com/cert.pem");
        _fake.Serve(elsewhere, _sns.CertificatePem);

        using var res = await PostAsync(_sns.Notification(Fixture(WorkStop), certUrl: elsewhere));

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(0, _fake.Requests(elsewhere));
        await AssertOnlyTheArchiveEventAsync();
    }

    [Fact]
    public async Task Another_topic_is_acknowledged_and_dropped()
    {
        using var res = await PostAsync(_sns.Notification(Fixture(WorkStop), topic: SnsSigner.ActivityTopic));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        await AssertOnlyTheArchiveEventAsync();
    }

    [Fact]
    public async Task The_permit_subscription_is_confirmed()
    {
        using var res = await PostAsync(_sns.SubscriptionConfirmation(), SnsMessageType("SubscriptionConfirmation"));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(1, _fake.Requests(SnsSigner.SubscribeUrl));
    }

    [Fact]
    public async Task Other_topics_are_never_confirmed()
    {
        var activity = new Uri("https://sns.eu-west-2.amazonaws.com/?Action=ConfirmSubscription&TopicArn=activity&Token=t");
        _fake.Serve(activity, "<ConfirmSubscriptionResponse/>");

        using var res = await PostAsync(_sns.SubscriptionConfirmation(SnsSigner.ActivityTopic, activity));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(0, _fake.Requests(activity));
    }

    [Fact]
    public async Task A_subscribe_link_off_SNS_is_never_followed()
    {
        var elsewhere = new Uri("https://example.com/?Action=ConfirmSubscription");
        _fake.Serve(elsewhere, "ok");

        using var res = await PostAsync(_sns.SubscriptionConfirmation(subscribeUrl: elsewhere));

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(0, _fake.Requests(elsewhere));
    }

    [Fact]
    public async Task Works_outside_the_chosen_authorities_are_dropped()
    {
        await RestartAsync(new Dictionary<string, string> { ["LiveFeed:Authorities"] = "9999, 1234" });

        using var res = await PostAsync(_sns.Notification(Fixture(WorkStop)));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        await AssertOnlyTheArchiveEventAsync();
    }

    [Fact]
    public async Task Works_in_the_chosen_authorities_are_kept()
    {
        await RestartAsync(new Dictionary<string, string> { ["LiveFeed:Authorities"] = "9999,2114" });

        using var res = await PostAsync(_sns.Notification(Fixture(WorkStop)));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        await using var db = pg.NewDb();
        Assert.Equal(2, await db.Events.CountAsync(Ct));
    }

    [Fact]
    public async Task A_signed_message_that_isnt_an_event_is_acknowledged()
    {
        using var res = await PostAsync(_sns.Notification("""{"hello":"world"}"""));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        await AssertOnlyTheArchiveEventAsync();
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"Type":"Notification"}""")]
    public async Task Anything_but_an_SNS_message_is_a_bad_request(string body)
    {
        using var res = await PostAsync(body);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task A_type_header_that_disagrees_is_a_bad_request()
    {
        using var res = await PostAsync(_sns.Notification(Fixture(WorkStop)), SnsMessageType("SubscriptionConfirmation"));

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        await AssertOnlyTheArchiveEventAsync();
    }

    [Fact]
    public async Task The_feed_takes_posts_only()
    {
        using var res = await _http.GetAsync(Url, Ct);

        // Like any other method an API path doesn't take: the /api fallback answers 404.
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    private void Start(IReadOnlyDictionary<string, string>? settings = null)
    {
        _app = new ApiFactory(pg.ConnectionString, settings, s =>
            s.AddHttpClient(SnsCertificates.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => _fake));
        _http = _app.CreateClient();
    }

    private async Task RestartAsync(IReadOnlyDictionary<string, string> settings)
    {
        _http.Dispose();
        await _app.DisposeAsync();
        Start(settings);
    }

    private static KeyValuePair<string, string> SnsMessageType(string type) => new("x-amz-sns-message-type", type);

    private async Task<HttpResponseMessage> PostAsync(string body, KeyValuePair<string, string>? header = null)
    {
        // SNS posts JSON as text/plain.
        using var req = new HttpRequestMessage(HttpMethod.Post, Url) { Content = new StringContent(body, Encoding.UTF8, "text/plain") };
        if (header is { } h) req.Headers.Add(h.Key, h.Value);
        return await _http.SendAsync(req, Ct);
    }

    private async Task AssertOnlyTheArchiveEventAsync()
    {
        await using var db = pg.NewDb();
        Assert.Equal(["archive"], await db.Events.Select(e => e.Source).ToListAsync(Ct));
    }

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    /// <summary>Stands in for SNS's web servers: serves set responses and counts requests. 404 for anything else.</summary>
    private sealed class FakeSns : HttpMessageHandler
    {
        private readonly ConcurrentDictionary<string, string> _bodies = new();
        private readonly ConcurrentDictionary<string, int> _requests = new();

        public void Serve(Uri url, string body) => _bodies[url.AbsoluteUri] = body;

        public int Requests(Uri url) => _requests.GetValueOrDefault(url.AbsoluteUri);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var key = request.RequestUri!.AbsoluteUri;
            _requests.AddOrUpdate(key, 1, (_, n) => n + 1);
            return Task.FromResult(_bodies.TryGetValue(key, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
