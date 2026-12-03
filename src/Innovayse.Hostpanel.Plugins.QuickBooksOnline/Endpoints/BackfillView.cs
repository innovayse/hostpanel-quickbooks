namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Endpoints;

/// <summary>The answer of the backfill status route; the admin page shows its members as stats.</summary>
/// <param name="CompletedUpTo">The moment up to which every changed invoice is synced, or <see langword="null"/> before the first complete run.</param>
/// <param name="InProgress">Whether a run stopped before its last page and the next request resumes it.</param>
/// <param name="LastRunAt">When a run last finished, or <see langword="null"/>.</param>
public sealed record BackfillView(DateTimeOffset? CompletedUpTo, bool InProgress, DateTimeOffset? LastRunAt);
