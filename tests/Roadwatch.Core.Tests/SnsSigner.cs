using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;
using Roadwatch.Core.StreetManager;

namespace Roadwatch.Core.Tests;

/// <summary>
/// Plays SNS in tests: a throwaway RSA certificate standing in for the one SNS publishes, and messages signed with
/// it exactly as SNS signs them. The API tests compile this file in by link.
/// </summary>
public sealed class SnsSigner : IDisposable
{
    public const string PermitTopic = "arn:aws:sns:eu-west-2:287813576808:prod-permit-topic";
    public const string ActivityTopic = "arn:aws:sns:eu-west-2:287813576808:prod-activity-topic";
    public static readonly Uri CertUrl = new("https://sns.eu-west-2.amazonaws.com/SimpleNotificationService-test.pem");
    public static readonly Uri SubscribeUrl = new("https://sns.eu-west-2.amazonaws.com/?Action=ConfirmSubscription&TopicArn=arn:aws:sns:eu-west-2:287813576808:prod-permit-topic&Token=test-token");

    private readonly RSA _key = RSA.Create(2048);

    public SnsSigner()
    {
        var request = new CertificateRequest("CN=sns.amazonaws.com", _key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        Certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    }

    public X509Certificate2 Certificate { get; }

    public string CertificatePem => Certificate.ExportCertificatePem();

    public string Notification(string message, string topic = PermitTopic, string version = "1", string? subject = null, Uri? certUrl = null) =>
        Sign(new JsonObject
        {
            ["Type"] = SnsMessage.Notification,
            ["MessageId"] = Guid.NewGuid().ToString(),
            ["TopicArn"] = topic,
            ["Subject"] = subject,
            ["Message"] = message,
            ["Timestamp"] = "2026-12-07T10:15:30.123Z",
            ["SignatureVersion"] = version,
            ["SigningCertURL"] = (certUrl ?? CertUrl).OriginalString,
            ["UnsubscribeURL"] = "https://sns.eu-west-2.amazonaws.com/?Action=Unsubscribe",
        });

    public string SubscriptionConfirmation(string topic = PermitTopic, Uri? subscribeUrl = null) =>
        Sign(new JsonObject
        {
            ["Type"] = SnsMessage.SubscriptionConfirmation,
            ["MessageId"] = Guid.NewGuid().ToString(),
            ["Token"] = "test-token",
            ["TopicArn"] = topic,
            ["Message"] = $"You have chosen to subscribe to the topic {topic}.\nTo confirm the subscription, visit the SubscribeURL included in this message.",
            ["SubscribeURL"] = (subscribeUrl ?? SubscribeUrl).OriginalString,
            ["Timestamp"] = "2026-12-07T10:15:30.123Z",
            ["SignatureVersion"] = "1",
            ["SigningCertURL"] = CertUrl.OriginalString,
        });

    /// <summary>Signs as SNS does: the string to sign is built from the parsed message, then the signature added.</summary>
    private string Sign(JsonObject json)
    {
        if (json["Subject"] is null) json.Remove("Subject");
        var unsigned = SnsMessage.Parse(new JsonObject(json.Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())))
        {
            ["Signature"] = "",
        }.ToJsonString());
        var hash = (string?)json["SignatureVersion"] == "2" ? HashAlgorithmName.SHA256 : HashAlgorithmName.SHA1;
        json["Signature"] = Convert.ToBase64String(_key.SignData(Encoding.UTF8.GetBytes(unsigned.StringToSign()), hash, RSASignaturePadding.Pkcs1));
        return json.ToJsonString();
    }

    public void Dispose()
    {
        Certificate.Dispose();
        _key.Dispose();
    }
}
