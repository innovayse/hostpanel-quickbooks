namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>The outcome of syncing a client.</summary>
/// <param name="Error">The error code that stopped the sync before it read every invoice, or <see langword="null"/> when it ran to the end.</param>
/// <param name="Synced">The number of invoices now synced or skipped.</param>
/// <param name="Pending">The number of invoices waiting for QuickBooks.</param>
/// <param name="Failed">The number of invoices that need the operator (a refusal, a missing mapping or a review).</param>
public sealed record ClientSyncReport(string? Error, int Synced, int Pending, int Failed);
