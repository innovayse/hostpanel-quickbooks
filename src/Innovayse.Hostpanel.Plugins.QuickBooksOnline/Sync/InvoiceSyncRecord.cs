namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>
/// What the plugin knows about one panel invoice in QuickBooks, kept in the plugin-wide store. Each QuickBooks id is set
/// only once QuickBooks answered the write, so a document is never reported as synced before it exists. It holds ids,
/// amounts and the invoice number only, never a client's name, e-mail or address.
/// </summary>
public sealed record InvoiceSyncRecord
{
    /// <summary>Gets the panel client id.</summary>
    public required int ClientId { get; init; }

    /// <summary>Gets the panel invoice id.</summary>
    public required int InvoiceId { get; init; }

    /// <summary>Gets the sync state.</summary>
    public required SyncState State { get; init; }

    /// <summary>Gets the highest panel document version this record has taken in; a lower version is stale and ignored.</summary>
    public long Version { get; init; }

    /// <summary>Gets the number the client sees on the invoice, or <see langword="null"/> before the first attempt.</summary>
    public string? Number { get; init; }

    /// <summary>Gets the invoice total as the panel last showed it.</summary>
    public decimal Total { get; init; }

    /// <summary>Gets the invoice currency as the panel last showed it, or <see langword="null"/> before the first attempt.</summary>
    public string? Currency { get; init; }

    /// <summary>Gets the panel's accounting status word (<c>open</c>, <c>settled</c>, ...), or <see langword="null"/>.</summary>
    public string? PanelStatus { get; init; }

    /// <summary>Gets the QuickBooks invoice id, or <see langword="null"/> before it is created.</summary>
    public string? QboInvoiceId { get; init; }

    /// <summary>Gets the fingerprint of the lines, dates and tax codes the QuickBooks invoice was last written with.</summary>
    public string? SyncedFingerprint { get; init; }

    /// <summary>Gets the QuickBooks payment ids by panel payment id.</summary>
    public IReadOnlyDictionary<int, string> Payments { get; init; } = new Dictionary<int, string>();

    /// <summary>Gets the QuickBooks refund receipt ids by panel refund id.</summary>
    public IReadOnlyDictionary<int, string> Refunds { get; init; } = new Dictionary<int, string>();

    /// <summary>Gets whether the QuickBooks invoice was voided because the panel cancelled it.</summary>
    public bool Voided { get; init; }

    /// <summary>Gets the stable code of the last error, or <see langword="null"/> after a clean attempt.</summary>
    public string? LastError { get; init; }

    /// <summary>Gets how many attempts were made.</summary>
    public int Attempts { get; init; }

    /// <summary>Gets when the last attempt ran, or <see langword="null"/>.</summary>
    public DateTimeOffset? LastAttemptAt { get; init; }

    /// <summary>Gets when the invoice was last fully synced, or <see langword="null"/>.</summary>
    public DateTimeOffset? SyncedAt { get; init; }

    /// <summary>Answers a copy that also holds a booked payment.</summary>
    /// <param name="paymentId">The panel payment id.</param>
    /// <param name="qboPaymentId">The QuickBooks payment id.</param>
    /// <returns>The copy.</returns>
    public InvoiceSyncRecord WithPayment(int paymentId, string qboPaymentId)
    {
        return this with { Payments = new Dictionary<int, string>(Payments) { [paymentId] = qboPaymentId } };
    }

    /// <summary>Answers a copy that also holds a booked refund.</summary>
    /// <param name="refundId">The panel refund id.</param>
    /// <param name="qboRefundId">The QuickBooks refund receipt id.</param>
    /// <returns>The copy.</returns>
    public InvoiceSyncRecord WithRefund(int refundId, string qboRefundId)
    {
        return this with { Refunds = new Dictionary<int, string>(Refunds) { [refundId] = qboRefundId } };
    }
}
