using System.Security.Cryptography;
using System.Text;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Security;

/// <summary>
/// Verifies the <c>intuit-signature</c> header of a webhook: the base64 of the HMAC-SHA256 of the raw request body,
/// keyed with the UTF-8 bytes of the app's verifier token. The comparison is constant time.
/// </summary>
public static class WebhookSignature
{
    /// <summary>The header Intuit sends the signature in.</summary>
    public const string HeaderName = "intuit-signature";

    /// <summary>The longest header value read; an HMAC-SHA256 in base64 is 44 characters.</summary>
    private const int MaxHeaderLength = 128;

    /// <summary>Tells whether a signature header matches a body.</summary>
    /// <param name="body">The raw request body.</param>
    /// <param name="signatureHeader">The header value, or <see langword="null"/> when absent.</param>
    /// <param name="verifierToken">The verifier token of the app.</param>
    /// <returns><see langword="true"/> only for a well-formed header that matches.</returns>
    public static bool IsValid(ReadOnlySpan<byte> body, string? signatureHeader, string verifierToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(verifierToken);

        if (string.IsNullOrEmpty(signatureHeader) || signatureHeader.Length > MaxHeaderLength)
        {
            return false;
        }

        var received = new byte[signatureHeader.Length];
        if (!Convert.TryFromBase64String(signatureHeader.Trim(), received, out var written))
        {
            return false;
        }

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(verifierToken), body);
        return written == expected.Length
            && CryptographicOperations.FixedTimeEquals(expected, received.AsSpan(0, written));
    }
}
