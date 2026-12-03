using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>
/// Builds the <c>requestid</c> of every write from the panel ids, so a retry of the same write carries the same key and
/// QuickBooks answers the first result instead of writing a second document. A changed write (a new customer
/// profile, a rewritten invoice) gets a new key from a hash of what changed. Every id is at most 50 characters.
/// </summary>
public static class RequestIds
{
    /// <summary>The number of hex characters of a content hash.</summary>
    private const int HashLength = 12;

    /// <summary>The key of creating the client's customer.</summary>
    /// <param name="instance">The installation id.</param>
    /// <param name="clientId">The panel client id.</param>
    /// <returns>The request id.</returns>
    public static string CustomerCreate(string instance, int clientId)
    {
        return $"hp{instance}-c{Id(clientId)}-new";
    }

    /// <summary>The key of updating the client's customer to a profile.</summary>
    /// <param name="instance">The installation id.</param>
    /// <param name="clientId">The panel client id.</param>
    /// <param name="fingerprint">The fingerprint of the profile written.</param>
    /// <returns>The request id.</returns>
    public static string CustomerUpdate(string instance, int clientId, string fingerprint)
    {
        return $"hp{instance}-c{Id(clientId)}-{fingerprint[..HashLength]}";
    }

    /// <summary>The key of creating an invoice.</summary>
    /// <param name="instance">The installation id.</param>
    /// <param name="invoiceId">The panel invoice id.</param>
    /// <returns>The request id.</returns>
    public static string InvoiceCreate(string instance, int invoiceId)
    {
        return $"hp{instance}-i{Id(invoiceId)}-new";
    }

    /// <summary>The key of rewriting an invoice with new lines, dates or tax codes.</summary>
    /// <param name="instance">The installation id.</param>
    /// <param name="invoiceId">The panel invoice id.</param>
    /// <param name="fingerprint">The fingerprint of what the invoice is written with.</param>
    /// <returns>The request id.</returns>
    public static string InvoiceRevision(string instance, int invoiceId, string fingerprint)
    {
        return $"hp{instance}-i{Id(invoiceId)}-{fingerprint[..HashLength]}";
    }

    /// <summary>The key of voiding an invoice.</summary>
    /// <param name="instance">The installation id.</param>
    /// <param name="invoiceId">The panel invoice id.</param>
    /// <returns>The request id.</returns>
    public static string InvoiceVoid(string instance, int invoiceId)
    {
        return $"hp{instance}-v{Id(invoiceId)}";
    }

    /// <summary>The key of one payment of an invoice.</summary>
    /// <param name="instance">The installation id.</param>
    /// <param name="paymentId">The panel payment id.</param>
    /// <returns>The request id.</returns>
    public static string Payment(string instance, int paymentId)
    {
        return $"hp{instance}-p{Id(paymentId)}";
    }

    /// <summary>The key of one refund of an invoice.</summary>
    /// <param name="instance">The installation id.</param>
    /// <param name="refundId">The panel refund id.</param>
    /// <returns>The request id.</returns>
    public static string Refund(string instance, int refundId)
    {
        return $"hp{instance}-r{Id(refundId)}";
    }

    /// <summary>Hashes a text to a short, stable fingerprint.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Twelve lower-case hex characters of its SHA-256.</returns>
    public static string Hash(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..HashLength].ToLowerInvariant();
    }

    /// <summary>Writes an id invariantly.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The text.</returns>
    private static string Id(int id)
    {
        return id.ToString(CultureInfo.InvariantCulture);
    }
}
