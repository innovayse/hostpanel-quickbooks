namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>One row of the sync table on the client's admin panel.</summary>
/// <param name="InvoiceId">The panel invoice id.</param>
/// <param name="Total">The invoice total as the panel last showed it.</param>
/// <param name="Currency">The ISO 4217 code.</param>
/// <param name="PanelStatus">The panel accounting status word, for example <c>settled</c>.</param>
/// <param name="State">The sync state word, for example <c>synced</c> or <c>needsMapping</c>.</param>
/// <param name="QboInvoiceId">The QuickBooks invoice id, or <see langword="null"/>.</param>
/// <param name="LastError">The stable code of the last error, or <see langword="null"/>.</param>
/// <param name="LastAttemptAt">When the last attempt ran, or <see langword="null"/>.</param>
public sealed record InvoiceStatusRow(
    int InvoiceId,
    decimal Total,
    string Currency,
    string PanelStatus,
    string State,
    string? QboInvoiceId,
    string? LastError,
    DateTimeOffset? LastAttemptAt);
