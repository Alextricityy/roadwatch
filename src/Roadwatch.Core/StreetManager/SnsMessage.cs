using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Roadwatch.Core.StreetManager;

/// <summary>
/// One Amazon SNS HTTPS delivery, the envelope the Street Manager live feed posts (ADR 0012). Its
/// <see cref="Message"/> is the event JSON, the same text as an archive member. Every value that is signed is kept as
/// the exact text that was sent, because the signature covers that text.
/// </summary>
public sealed partial record SnsMessage
{
    public const string Notification = "Notification";
    public const string SubscriptionConfirmation = "SubscriptionConfirmation";
    public const string UnsubscribeConfirmation = "UnsubscribeConfirmation";

    public required string Type { get; init; }
    public required string MessageId { get; init; }
    public required string TopicArn { get; init; }
    public required string Message { get; init; }
    public required string Timestamp { get; init; }
    public required string SignatureVersion { get; init; }
    public required string Signature { get; init; }
    public required Uri SigningCertUrl { get; init; }

    /// <summary>Notifications only, and only when the publisher set one.</summary>
    public string? Subject { get; init; }

    /// <summary>Subscription and unsubscribe confirmations only.</summary>
    public string? Token { get; init; }

    /// <summary>Subscription and unsubscribe confirmations only: a GET to it confirms the subscription.</summary>
    public Uri? SubscribeUrl { get; init; }

    /// <exception cref="FormatException">The text isn't an SNS message of a type Roadwatch knows.</exception>
    public static SnsMessage Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) throw new FormatException("Not an SNS message: not a JSON object");
            var type = Required(r, "Type");
            if (type is not (Notification or SubscriptionConfirmation or UnsubscribeConfirmation))
                throw new FormatException($"Not an SNS message type Roadwatch knows: {type}");
            var confirmation = type != Notification;
            return new SnsMessage
            {
                Type = type,
                MessageId = Required(r, "MessageId"),
                TopicArn = Required(r, "TopicArn"),
                Message = Required(r, "Message"),
                Timestamp = Required(r, "Timestamp"),
                SignatureVersion = Required(r, "SignatureVersion"),
                Signature = Required(r, "Signature"),
                // SNS's HTTP deliveries spell it SigningCertURL; Lambda's copy of the same envelope says SigningCertUrl.
                SigningCertUrl = Url(Optional(r, "SigningCertURL") ?? Required(r, "SigningCertUrl"), "SigningCertURL"),
                Subject = confirmation ? null : Optional(r, "Subject"),
                Token = confirmation ? Required(r, "Token") : null,
                SubscribeUrl = confirmation ? Url(Required(r, "SubscribeURL"), "SubscribeURL") : null,
            };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new FormatException($"Not an SNS message: {e.Message}", e);
        }
    }

    /// <summary>
    /// The text SNS signs: each field's name and value on lines of their own, in this fixed order, for the fields
    /// the message type has (Subject only when present).
    /// </summary>
    public string StringToSign()
    {
        var b = new StringBuilder();
        void Add(string name, string? value)
        {
            if (value is not null) b.Append(name).Append('\n').Append(value).Append('\n');
        }

        Add("Message", Message);
        Add("MessageId", MessageId);
        if (Type == Notification)
        {
            Add("Subject", Subject);
            Add("Timestamp", Timestamp);
            Add("TopicArn", TopicArn);
            Add("Type", Type);
        }
        else
        {
            Add("SubscribeURL", SubscribeUrl!.OriginalString);
            Add("Timestamp", Timestamp);
            Add("Token", Token);
            Add("TopicArn", TopicArn);
            Add("Type", Type);
        }
        return b.ToString();
    }

    /// <summary>
    /// Whether the message was signed by the key in <paramref name="certificate"/>: RSA with SHA-1 for signature
    /// version 1 (what the Street Manager topics use), SHA-256 for version 2. Where the certificate came from is
    /// the caller's check (<see cref="IsSnsUrl"/>).
    /// </summary>
    public bool IsSignedBy(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        var hash = SignatureVersion switch
        {
            // SHA-1 because SNS signature version 1 is defined with it; the publisher picks the version, not us.
#pragma warning disable CA5350
            "1" => HashAlgorithmName.SHA1,
#pragma warning restore CA5350
            "2" => HashAlgorithmName.SHA256,
            _ => default,
        };
        if (hash == default) return false;

        byte[] signature;
        try
        {
            signature = Convert.FromBase64String(Signature);
        }
        catch (FormatException)
        {
            return false;
        }

        using var rsa = certificate.GetRSAPublicKey();
        return rsa is not null && rsa.VerifyData(Encoding.UTF8.GetBytes(StringToSign()), signature, hash, RSASignaturePadding.Pkcs1);
    }

    /// <summary>
    /// Whether a URL in a message (the signing certificate, the subscribe link) is Amazon SNS's own: HTTPS on the
    /// default port, host <c>sns.&lt;region&gt;.amazonaws.com</c>, nothing else. Anything else could be anyone's.
    /// </summary>
    public static bool IsSnsUrl(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return url.IsAbsoluteUri
            && url.Scheme == Uri.UriSchemeHttps
            && url.IsDefaultPort
            && string.IsNullOrEmpty(url.UserInfo)
            && SnsHost().IsMatch(url.IdnHost);
    }

    /// <summary>True if <paramref name="url"/> is SNS's own host for the region of <paramref name="topicArn"/>.</summary>
    public static bool IsInTopicRegion(Uri url, string topicArn)
    {
        ArgumentNullException.ThrowIfNull(url);
        var parts = (topicArn ?? "").Split(':');
        return parts.Length >= 6 && parts[2] == "sns" && parts[3].Length > 0
            && string.Equals(url.IdnHost, $"sns.{parts[3]}.amazonaws.com", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary><see cref="IsSnsUrl"/>, and the path names a certificate file.</summary>
    public static bool IsSnsCertificateUrl(Uri url) =>
        IsSnsUrl(url) && url.AbsolutePath.EndsWith(".pem", StringComparison.OrdinalIgnoreCase);

    // Only SNS's regional hosts (sns.eu-west-2.amazonaws.com): a looser label would also take hosts other AWS services
    // serve for their customers, such as an S3 bucket named "sns" (sns.s3.amazonaws.com).
    [GeneratedRegex(@"^sns\.[a-z]{2}(?:-[a-z]+)+-[0-9]+\.amazonaws\.com$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SnsHost();

    private static string Required(JsonElement r, string name) =>
        Optional(r, name) ?? throw new FormatException($"Not an SNS message: no {name}");

    private static string? Optional(JsonElement r, string name) =>
        r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static Uri Url(string value, string name) =>
        Uri.TryCreate(value, UriKind.Absolute, out var url) ? url : throw new FormatException($"Not an SNS message: {name} isn't a URL");
}
