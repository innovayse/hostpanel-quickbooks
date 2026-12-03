namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>
/// Where the backfill stands, kept in the plugin-wide store so a run that stopped (QuickBooks unreachable, the page limit of
/// one request) resumes at the page it stopped on, and the next run reads only what changed since the last complete one.
/// </summary>
public sealed record BackfillCheckpoint
{
    /// <summary>
    /// Gets the moment up to which every invoice the panel changed is in QuickBooks or recorded with its error, or
    /// <see langword="null"/> before the first complete run. The next run reads documents changed at or after it.
    /// </summary>
    public DateTimeOffset? CompletedUpTo { get; init; }

    /// <summary>Gets when the unfinished run began, or <see langword="null"/> when no run is unfinished.</summary>
    public DateTimeOffset? RunStartedAt { get; init; }

    /// <summary>Gets the <c>ChangedSince</c> the unfinished run reads with (the host binds a cursor to its query).</summary>
    public DateTimeOffset? RunChangedSince { get; init; }

    /// <summary>Gets the cursor of the next page of the unfinished run, or <see langword="null"/> for its first page.</summary>
    public string? Cursor { get; init; }

    /// <summary>Gets how many invoices the unfinished run has left needing the operator.</summary>
    public int RunFailed { get; init; }

    /// <summary>Gets when a run last finished, or <see langword="null"/>.</summary>
    public DateTimeOffset? LastRunAt { get; init; }
}
