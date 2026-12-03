using System.Security.Cryptography;
using System.Text;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Security;

/// <summary>
/// Encrypts the OAuth tokens before they reach the plugin store, which keeps plain text. AES-256-GCM with a fresh
/// nonce per value; the key is derived with HKDF-SHA256 from the client secret, which the host keeps as an encrypted
/// secret setting, so the store alone never reveals a token. A changed client secret makes the stored tokens
/// unreadable, and the plugin then asks the operator to connect again: it fails closed, never open.
/// </summary>
public sealed class TokenProtector
{
    /// <summary>The prefix of a protected value; it names the format so a later one can be told apart.</summary>
    private const string FormatPrefix = "v1.";

    /// <summary>The AES key size in bytes.</summary>
    private const int KeySize = 32;

    /// <summary>The HKDF context that binds the derived key to this one use.</summary>
    private static readonly byte[] KeyInfo = Encoding.UTF8.GetBytes("hostpanel:quickbooks-online:token-store:v1");

    /// <summary>The derived key.</summary>
    private readonly byte[] _key;

    /// <summary>Initializes the protector.</summary>
    /// <param name="clientSecret">The OAuth client secret the key is derived from.</param>
    /// <exception cref="ArgumentException">Thrown when the secret is empty.</exception>
    public TokenProtector(string clientSecret)
    {
        ArgumentException.ThrowIfNullOrEmpty(clientSecret);
        _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(clientSecret), KeySize, salt: null, info: KeyInfo);
    }

    /// <summary>Encrypts a value.</summary>
    /// <param name="plaintext">The value.</param>
    /// <returns>The protected text: the format prefix and the base64 of nonce, tag and cipher text.</returns>
    public string Protect(string plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);

        var input = Encoding.UTF8.GetBytes(plaintext);
        var nonceSize = AesGcm.NonceByteSizes.MaxSize;
        var tagSize = AesGcm.TagByteSizes.MaxSize;
        var output = new byte[nonceSize + tagSize + input.Length];
        var nonce = output.AsSpan(0, nonceSize);
        var tag = output.AsSpan(nonceSize, tagSize);
        var cipher = output.AsSpan(nonceSize + tagSize);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(_key, tagSize);
        aes.Encrypt(nonce, input, cipher, tag);
        return FormatPrefix + Convert.ToBase64String(output);
    }

    /// <summary>Decrypts a value written by <see cref="Protect"/>.</summary>
    /// <param name="protectedText">The protected text.</param>
    /// <returns>The value, or <see langword="null"/> when it is not readable with this key (tampered, or another secret).</returns>
    public string? TryUnprotect(string protectedText)
    {
        ArgumentNullException.ThrowIfNull(protectedText);

        if (!protectedText.StartsWith(FormatPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        byte[] data;
        try
        {
            data = Convert.FromBase64String(protectedText[FormatPrefix.Length..]);
        }
        catch (FormatException)
        {
            return null;
        }

        var nonceSize = AesGcm.NonceByteSizes.MaxSize;
        var tagSize = AesGcm.TagByteSizes.MaxSize;
        if (data.Length < nonceSize + tagSize)
        {
            return null;
        }

        var plain = new byte[data.Length - nonceSize - tagSize];
        try
        {
            using var aes = new AesGcm(_key, tagSize);
            aes.Decrypt(data.AsSpan(0, nonceSize), data.AsSpan(nonceSize + tagSize), data.AsSpan(nonceSize, tagSize), plain);
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }

        return Encoding.UTF8.GetString(plain);
    }
}
