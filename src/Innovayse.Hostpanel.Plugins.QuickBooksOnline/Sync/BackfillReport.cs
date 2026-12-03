namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>The outcome of one backfill request.</summary>
/// <param name="Processed">The number of invoices read from the panel in this request.</param>
/// <param name="Synced">The number now synced or skipped.</param>
/// <param name="Pending">The number waiting for QuickBooks.</param>
/// <param name="Failed">The number that need the operator (a refusal, a missing mapping or a review).</param>
/// <param name="Complete">
/// Whether the run reached the last page. <see langword="false"/> means the request stopped early (QuickBooks could not be
/// reached, or the page limit of one request was reached) and the next request resumes where this one stopped.
/// </param>
/// <param name="Error">The error code that stopped the run, or <see langword="null"/>.</param>
public sealed record BackfillReport(int Processed, int Synced, int Pending, int Failed, bool Complete, string? Error);
