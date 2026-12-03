namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>
/// What the plugin keeps about one panel client: its QuickBooks customer and the ids of its invoice records, so the client's
/// admin panel can list them without reading every document. It holds ids and a fingerprint only, never a name or address.
/// </summary>
public sealed record ClientRecord
{
    /// <summary>Gets the QuickBooks customer id, or <see langword="null"/> before the customer was created.</summary>
    public string? QboCustomerId { get; init; }

    /// <summary>Gets the fingerprint of the customer data last written, to tell whether the client changed.</summary>
    public string? Fingerprint { get; init; }

    /// <summary>Gets the panel ids of the client's invoices that have a sync record.</summary>
    public IReadOnlyList<int> InvoiceIds { get; init; } = [];
}
