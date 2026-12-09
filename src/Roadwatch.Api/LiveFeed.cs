using System.Collections.Concurrent;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Roadwatch.Core.StreetManager;
using Roadwatch.Data;

namespace Roadwatch.Api;

/// <summary>Configuration section <c>LiveFeed</c>.</summary>
public sealed class LiveFeedOptions
{
    /// <summary>DfT's production permit topic. Its activity and section 58 topics also post here; they're ignored.</summary>
    public const string PermitTopic = "arn:aws:sns:eu-west-2:287813576808:prod-permit-topic";

    /// <summary>The one SNS topic accepted: messages from any other are acknowledged and dropped, and never confirmed.</summary>
    public string TopicArn { get; set; } = PermitTopic;

    /// <summary>
    /// Highway authorities' SWA codes, comma-separated, whose works are kept (production: <c>2114</c>, the Isle of
    /// Wight, as the monthly import). Empty keeps all of England.
    /// </summary>
    public string? Authorities { get; set; }

    public IReadOnlySet<string> AuthoritySet() =>
        (Authorities ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
}

/// <summary>
/// Fetches and keeps SNS signing certificates. Only from Amazon SNS's own host (checked before any request), over
/// HTTPS, so the TLS connection is what vouches for the certificate. SNS uses one or two at a time.
/// </summary>
public sealed class SnsCertificates(IHttpClientFactory http, TimeProvider clock)
{
    public const string HttpClientName = "sns";

    private const int MaxKept = 16;
    private readonly ConcurrentDictionary<string, X509Certificate2> _kept = new(StringComparer.Ordinal);

    /// <summary>The certificate at <paramref name="url"/>, or null if it isn't SNS's, can't be read or isn't valid now.</summary>
    /// <exception cref="HttpRequestException">SNS couldn't be reached (worth a retry).</exception>
    public async Task<X509Certificate2?> GetAsync(Uri url, CancellationToken ct)
    {
        if (!SnsMessage.IsSnsCertificateUrl(url)) return null;
        if (!_kept.TryGetValue(url.AbsoluteUri, out var cert))
        {
            using var res = await http.CreateClient(HttpClientName).GetAsync(url, ct);
            if (!res.IsSuccessStatusCode) return null;
            var pem = await res.Content.ReadAsStringAsync(ct);
            try
            {
                cert = X509Certificate2.CreateFromPem(pem);
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                return null;
            }
            if (_kept.Count >= MaxKept) _kept.Clear();
            cert = _kept.GetOrAdd(url.AbsoluteUri, cert);
        }
        var now = clock.GetUtcNow().UtcDateTime;
        return now >= cert.NotBefore.ToUniversalTime() && now <= cert.NotAfter.ToUniversalTime() ? cert : null;
    }
}

/// <summary>
/// The Street Manager live feed (ADR 0012): DfT's SNS topic posts each permit event here seconds after it happens.
/// Every message must carry a valid SNS signature from a certificate on SNS's own host, and come from the configured
/// topic, before anything is done with it. A subscription confirmation for that topic is confirmed straight away.
/// Notifications go through the same ingest as the archive (ADR 0004), so repeats and overlaps change nothing.
/// Status codes follow SNS's retry rules: 5xx when trying again could help (the database or SNS was unreachable),
/// 2xx when the message was taken or deliberately dropped, 4xx when it was never a genuine message.
/// </summary>
internal static partial class LiveFeed
{
    public const string Path = "/feed/street-manager";
    public const string LiveSource = "live";

    /// <summary>SNS messages are at most 256 KB; leave room for the envelope's escaping.</summary>
    private const int MaxBodyBytes = 1024 * 1024;

    public static void MapLiveFeed(this RouteGroupBuilder api)
    {
        api.MapPost(Path, Receive)
           .RequireRateLimiting("feed")
           .ExcludeFromDescription();
    }

    private static async Task<IResult> Receive(
        HttpRequest request, SnsCertificates certificates, IOptions<LiveFeedOptions> options, IServiceProvider services,
        IHttpClientFactory http, ILoggerFactory logs, CancellationToken ct)
    {
        var log = logs.CreateLogger(typeof(LiveFeed).FullName!);
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) size.MaxRequestBodySize = MaxBodyBytes;
        if (request.ContentLength > MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

        string body;
        using (var reader = new StreamReader(request.Body, Encoding.UTF8))
            body = await reader.ReadToEndAsync(ct);

        SnsMessage message;
        try
        {
            message = SnsMessage.Parse(body);
        }
        catch (FormatException)
        {
            return Results.BadRequest();
        }
        // SNS repeats the type in a header; a message that disagrees with itself isn't one of SNS's.
        if (request.Headers["x-amz-sns-message-type"] is { Count: > 0 } header && header.ToString() != message.Type)
            return Results.BadRequest();

        var opts = options.Value;
        // The signing certificate must come from SNS in the configured topic's region, not just any SNS-shaped host.
        if (!SnsMessage.IsInTopicRegion(message.SigningCertUrl, opts.TopicArn))
        {
            NotSigned(log, message.MessageId);
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
        var cert = await certificates.GetAsync(message.SigningCertUrl, ct);
        if (cert is null || !message.IsSignedBy(cert))
        {
            NotSigned(log, message.MessageId);
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!string.Equals(message.TopicArn, opts.TopicArn, StringComparison.Ordinal))
        {
            // DfT subscribes the endpoint to its other topics too, and says to ignore what you don't want.
            OtherTopic(log, message.Type, message.TopicArn);
            return Results.Ok();
        }

        switch (message.Type)
        {
            case SnsMessage.SubscriptionConfirmation:
                if (message.SubscribeUrl is not { } subscribe || !SnsMessage.IsSnsUrl(subscribe)) return Results.BadRequest();
                using (var res = await http.CreateClient(SnsCertificates.HttpClientName).GetAsync(subscribe, ct))
                {
                    if (!res.IsSuccessStatusCode)
                    {
                        NotConfirmed(log, message.TopicArn, (int)res.StatusCode);
                        return Results.StatusCode(StatusCodes.Status502BadGateway);
                    }
                }
                Confirmed(log, message.TopicArn);
                return Results.Ok();

            case SnsMessage.UnsubscribeConfirmation:
                Unsubscribed(log, message.TopicArn);
                return Results.Ok();
        }

        // A notification. If it can't be read, sending it again won't help, and next month's archive has it anyway.
        IngestItem item;
        try
        {
            var e = StreetManagerEvent.Parse(message.Message);
            if (!e.IsPermit) return Results.Ok();
            item = new IngestItem(e, PermitSnapshot.From(e));
        }
        catch (FormatException ex)
        {
            Unreadable(log, message.MessageId, ex.Message);
            return Results.Ok();
        }

        var authorities = opts.AuthoritySet();
        if (authorities.Count > 0 && !authorities.Contains(item.Permit!.HighwayAuthoritySwaCode)) return Results.Ok();

        // A database error propagates as a 500, so SNS delivers the event again.
        await using var scope = services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<EventIngestor>().IngestAsync([item], LiveSource, ct);
        Received(log, item.Event.EventReference, item.Event.EventType, result.NewEvents == 1);
        return Results.Ok();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Live feed: message {MessageId} isn't signed by SNS; refused")]
    private static partial void NotSigned(ILogger log, string messageId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Live feed: {Type} from {TopicArn}, not the configured topic; ignored")]
    private static partial void OtherTopic(ILogger log, string type, string topicArn);

    [LoggerMessage(Level = LogLevel.Information, Message = "Live feed: subscription to {TopicArn} confirmed")]
    private static partial void Confirmed(ILogger log, string topicArn);

    [LoggerMessage(Level = LogLevel.Error, Message = "Live feed: confirming the subscription to {TopicArn} failed with HTTP {Status}")]
    private static partial void NotConfirmed(ILogger log, string topicArn, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Live feed: unsubscribed from {TopicArn}")]
    private static partial void Unsubscribed(ILogger log, string topicArn);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Live feed: message {MessageId} has no readable event: {Reason}")]
    private static partial void Unreadable(ILogger log, string messageId, string reason);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Live feed: event {EventReference} ({EventType}), new: {New}")]
    private static partial void Received(ILogger log, long eventReference, string eventType, bool @new);
}
