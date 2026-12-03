using System.Security.Cryptography;
using System.Text;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Security;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Security;

/// <summary>The <c>intuit-signature</c> check: base64 HMAC-SHA256 of the raw body keyed with the verifier token.</summary>
public sealed class WebhookSignatureTests
{
    /// <summary>A test verifier token, not a credential.</summary>
    private const string Verifier = "test-verifier-token";

    /// <summary>A notification body shaped as the Intuit webhook documentation shows it.</summary>
    private static readonly byte[] Body = Encoding.UTF8.GetBytes(
        """{"eventNotifications":[{"realmId":"1185883450","dataChangeEvent":{"entities":[{"name":"Invoice","id":"130","operation":"Update","lastUpdated":"2015-10-05T14:42:19-0700"}]}}]}""");

    /// <summary>The signature of the body with the right key matches.</summary>
    [Fact]
    public void MatchingSignature_IsValid()
    {
        WebhookSignature.IsValid(Body, Sign(Body, Verifier), Verifier).Should().BeTrue();
    }

    /// <summary>A signature made with another key, over another body, or missing, does not match.</summary>
    [Fact]
    public void OtherSignatures_AreRefused()
    {
        WebhookSignature.IsValid(Body, Sign(Body, "another-token"), Verifier).Should().BeFalse();
        WebhookSignature.IsValid(Body, Sign([.. Body, (byte)' '], Verifier), Verifier).Should().BeFalse();
        WebhookSignature.IsValid(Body, null, Verifier).Should().BeFalse();
        WebhookSignature.IsValid(Body, "not base64!", Verifier).Should().BeFalse();
        WebhookSignature.IsValid(Body, new string('A', 500), Verifier).Should().BeFalse();
    }

    /// <summary>Signs a body as Intuit does.</summary>
    /// <param name="body">The body.</param>
    /// <param name="key">The verifier token.</param>
    /// <returns>The header value.</returns>
    private static string Sign(byte[] body, string key)
    {
        return Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), body));
    }
}
