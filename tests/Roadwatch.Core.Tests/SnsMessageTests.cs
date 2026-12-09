using System.Text.Json.Nodes;
using Roadwatch.Core.StreetManager;
using static Roadwatch.Core.Tests.Fixture;

namespace Roadwatch.Core.Tests;

public sealed class SnsMessageTests : IDisposable
{
    private readonly SnsSigner _sns = new();

    public void Dispose() => _sns.Dispose();

    [Fact]
    public void Reads_a_notification_and_its_event()
    {
        var m = SnsMessage.Parse(_sns.Notification(Text(WorkStart)));

        Assert.Equal(SnsMessage.Notification, m.Type);
        Assert.Equal(SnsSigner.PermitTopic, m.TopicArn);
        Assert.Equal(SnsSigner.CertUrl, m.SigningCertUrl);
        Assert.Null(m.SubscribeUrl);
        Assert.Equal(168382421, StreetManagerEvent.Parse(m.Message).EventReference);
    }

    [Fact]
    public void A_notification_signs_its_fields_in_SNS_order()
    {
        // The format from AWS's "Verifying the signatures of Amazon SNS messages": name, value, each on its own line.
        var m = Message(new()
        {
            ["Type"] = "Notification", ["MessageId"] = "id-1", ["TopicArn"] = SnsSigner.PermitTopic, ["Subject"] = "Hi",
            ["Message"] = "{\"a\":1}\nsecond line", ["Timestamp"] = "2026-12-07T10:15:30.123Z",
        });

        Assert.Equal(
            "Message\n{\"a\":1}\nsecond line\nMessageId\nid-1\nSubject\nHi\nTimestamp\n2026-12-07T10:15:30.123Z\n" +
            $"TopicArn\n{SnsSigner.PermitTopic}\nType\nNotification\n",
            m.StringToSign());
    }

    [Fact]
    public void A_notification_without_a_subject_leaves_it_out()
    {
        var m = Message(new()
        {
            ["Type"] = "Notification", ["MessageId"] = "id-1", ["TopicArn"] = SnsSigner.PermitTopic, ["Message"] = "x",
            ["Timestamp"] = "t",
        });

        Assert.Equal($"Message\nx\nMessageId\nid-1\nTimestamp\nt\nTopicArn\n{SnsSigner.PermitTopic}\nType\nNotification\n", m.StringToSign());
    }

    [Fact]
    public void A_confirmation_signs_its_link_and_token()
    {
        var m = Message(new()
        {
            ["Type"] = "SubscriptionConfirmation", ["MessageId"] = "id-2", ["TopicArn"] = SnsSigner.PermitTopic,
            ["Message"] = "m", ["Timestamp"] = "t", ["Token"] = "tok", ["SubscribeURL"] = SnsSigner.SubscribeUrl.OriginalString,
        });

        Assert.Equal(
            $"Message\nm\nMessageId\nid-2\nSubscribeURL\n{SnsSigner.SubscribeUrl.OriginalString}\nTimestamp\nt\nToken\ntok\n" +
            $"TopicArn\n{SnsSigner.PermitTopic}\nType\nSubscriptionConfirmation\n",
            m.StringToSign());
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    public void Checks_the_signature(string version)
    {
        var m = SnsMessage.Parse(_sns.Notification(Text(WorkStart), version: version));

        Assert.True(m.IsSignedBy(_sns.Certificate));
    }

    [Fact]
    public void A_changed_message_fails_the_check()
    {
        var json = JsonNode.Parse(_sns.Notification(Text(WorkStart)))!;
        json["Message"] = Text(Latest);

        Assert.False(SnsMessage.Parse(json.ToJsonString()).IsSignedBy(_sns.Certificate));
    }

    [Fact]
    public void Another_key_fails_the_check()
    {
        using var other = new SnsSigner();

        Assert.False(SnsMessage.Parse(_sns.Notification(Text(WorkStart))).IsSignedBy(other.Certificate));
    }

    [Theory]
    [InlineData("3")]
    [InlineData("")]
    public void An_unknown_signature_version_fails_the_check(string version)
    {
        var json = JsonNode.Parse(_sns.Notification(Text(WorkStart)))!;
        json["SignatureVersion"] = version;

        Assert.False(SnsMessage.Parse(json.ToJsonString()).IsSignedBy(_sns.Certificate));
    }

    [Fact]
    public void A_signature_that_isnt_base64_fails_the_check()
    {
        var json = JsonNode.Parse(_sns.Notification(Text(WorkStart)))!;
        json["Signature"] = "not base64!";

        Assert.False(SnsMessage.Parse(json.ToJsonString()).IsSignedBy(_sns.Certificate));
    }

    [Theory]
    [InlineData("https://sns.eu-west-2.amazonaws.com/SimpleNotificationService-a86cb10b4e1f29c941702d737128f7b6.pem", true)]
    [InlineData("https://SNS.us-east-1.AMAZONAWS.com/cert.pem", true)]
    [InlineData("http://sns.eu-west-2.amazonaws.com/cert.pem", false)]
    [InlineData("https://sns.eu-west-2.amazonaws.com:8443/cert.pem", false)]
    [InlineData("https://sns.eu-west-2.amazonaws.com.example.com/cert.pem", false)]
    [InlineData("https://example.com/sns.eu-west-2.amazonaws.com/cert.pem", false)]
    [InlineData("https://user@sns.eu-west-2.amazonaws.com/cert.pem", false)]
    [InlineData("https://s3.eu-west-2.amazonaws.com/cert.pem", false)]
    [InlineData("https://sns.eu-west-2.amazonaws.com/cert.txt", false)]
    [InlineData("https://sns.s3.amazonaws.com/cert.pem", false)]
    [InlineData("https://sns.s3-eu-west-1.amazonaws.com/cert.pem", false)]
    [InlineData("https://sns.execute-api.amazonaws.com/cert.pem", false)]
    public void Certificates_come_only_from_SNS(string url, bool trusted) =>
        Assert.Equal(trusted, SnsMessage.IsSnsCertificateUrl(new Uri(url)));

    [Theory]
    [InlineData("https://sns.eu-west-2.amazonaws.com/cert.pem", "arn:aws:sns:eu-west-2:287813576808:prod-permit-topic", true)]
    [InlineData("https://SNS.EU-WEST-2.amazonaws.com/cert.pem", "arn:aws:sns:eu-west-2:287813576808:prod-permit-topic", true)]
    [InlineData("https://sns.us-east-1.amazonaws.com/cert.pem", "arn:aws:sns:eu-west-2:287813576808:prod-permit-topic", false)]
    [InlineData("https://sns.eu-west-2.amazonaws.com/cert.pem", "not an arn", false)]
    public void The_certificate_host_must_be_in_the_topics_region(string url, string topic, bool trusted) =>
        Assert.Equal(trusted, SnsMessage.IsInTopicRegion(new Uri(url), topic));

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"Type":"Something"}""")]
    [InlineData("""{"Type":"Notification","MessageId":"x"}""")]
    public void Anything_else_is_a_format_error(string text) =>
        Assert.Throws<FormatException>(() => SnsMessage.Parse(text));

    [Fact]
    public void A_confirmation_needs_its_link()
    {
        var json = JsonNode.Parse(_sns.SubscriptionConfirmation())!;
        json.AsObject().Remove("SubscribeURL");

        Assert.Throws<FormatException>(() => SnsMessage.Parse(json.ToJsonString()));
    }

    private static SnsMessage Message(JsonObject fields)
    {
        fields["SignatureVersion"] = "1";
        fields["Signature"] = "";
        fields["SigningCertURL"] = SnsSigner.CertUrl.OriginalString;
        return SnsMessage.Parse(fields.ToJsonString());
    }
}
