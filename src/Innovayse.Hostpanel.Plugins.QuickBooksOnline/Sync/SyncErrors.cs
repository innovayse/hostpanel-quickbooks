using System.Globalization;
using System.Text;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>The stable error codes kept on a sync record and shown to the operator. None carries vendor free text or client data.</summary>
public static class SyncErrors
{
    /// <summary>QuickBooks Online is not connected, or the connection was lost.</summary>
    public const string NotConnected = "not_connected";

    /// <summary>QuickBooks could not be reached, throttled or failed on its side; retried with the same request id.</summary>
    public const string VendorUnavailable = "vendor_unavailable";

    /// <summary>QuickBooks answered with something the plugin could not read.</summary>
    public const string VendorInvalidReply = "vendor_invalid_reply";

    /// <summary>The prefix of a refusal by QuickBooks; the vendor's numeric code follows, for example <c>vendor_rejected:6240</c>.</summary>
    public const string VendorRejectedPrefix = "vendor_rejected";

    /// <summary>The invoice currency has no account mapping.</summary>
    public const string CurrencyNotMapped = "currency_not_mapped";

    /// <summary>The prefix of a tax without a mapping; its name, rate and jurisdiction follow.</summary>
    public const string TaxNotMappedPrefix = "tax_not_mapped";

    /// <summary>The taxes of one line map to different QuickBooks tax codes, so no single code can be set on the line.</summary>
    public const string TaxCodesDiffer = "tax_codes_differ";

    /// <summary>The panel changed the invoice after a payment was booked; the operator corrects QuickBooks by hand.</summary>
    public const string TotalChangedAfterPayment = "total_changed_after_payment";

    /// <summary>The panel cancelled an invoice whose payment is already booked; the operator corrects QuickBooks by hand.</summary>
    public const string CancelledAfterPayment = "cancelled_after_payment";

    /// <summary>The panel reversed a payment (a chargeback or a correction); QuickBooks has no safe automatic booking for it.</summary>
    public const string PaymentReversalNotBooked = "payment_reversal_not_booked";

    /// <summary>The panel reopened an invoice that was cancelled and voided in QuickBooks; a voided QuickBooks invoice cannot be restored.</summary>
    public const string ReopenedAfterVoid = "reopened_after_void";

    /// <summary>The client's documents were not all read: the scan stopped at its page limit.</summary>
    public const string ScanLimitReached = "scan_limit_reached";

    /// <summary>The longest part of a tax name kept in an error code.</summary>
    private const int MaxNameLength = 40;

    /// <summary>Builds the error code of a tax without a mapping, for example <c>tax_not_mapped:VAT:20:DE</c>.</summary>
    /// <param name="name">The tax name as the panel writes it.</param>
    /// <param name="rate">The rate in percent.</param>
    /// <param name="jurisdiction">The jurisdiction, or <see langword="null"/>.</param>
    /// <returns>The code; the name and jurisdiction keep letters, digits, spaces and the characters <c>. - _</c> only.</returns>
    public static string TaxNotMapped(string name, decimal rate, string? jurisdiction)
    {
        ArgumentNullException.ThrowIfNull(name);

        var code = new StringBuilder(TaxNotMappedPrefix)
            .Append(':').Append(Clean(name))
            .Append(':').Append(rate.ToString("0.####", CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(jurisdiction))
        {
            code.Append(':').Append(Clean(jurisdiction));
        }

        return code.ToString();
    }

    /// <summary>Keeps the harmless characters of a text, so a code never carries markup or control characters.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The cleaned, trimmed and shortened text.</returns>
    private static string Clean(string text)
    {
        var kept = new string(text.Where(character => char.IsAsciiLetterOrDigit(character) || character is ' ' or '.' or '-' or '_').ToArray()).Trim();
        return kept.Length > MaxNameLength ? kept[..MaxNameLength] : kept;
    }
}
