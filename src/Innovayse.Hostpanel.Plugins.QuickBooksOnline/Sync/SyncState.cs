namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>The sync state of one panel invoice. Values start at 1; 0 is not a state.</summary>
public enum SyncState
{
    /// <summary>Not synced yet, or a step is waiting: QuickBooks could not be reached or is not connected. Retried as is.</summary>
    Pending = 1,

    /// <summary>Every document the invoice needs is in QuickBooks.</summary>
    Synced = 2,

    /// <summary>QuickBooks refused a document, or the panel changed in a way the plugin cannot book; the operator fixes the cause and retries.</summary>
    Failed = 3,

    /// <summary>Nothing to send: an invoice cancelled before it was ever sent.</summary>
    Skipped = 4,

    /// <summary>Everything the plugin can book is in QuickBooks, but the panel shows something it cannot book (a reversed payment); the operator books it by hand.</summary>
    NeedsReview = 5,

    /// <summary>The operator has not mapped a currency or a tax the invoice needs; the invoice is not sent until the mapping is set.</summary>
    NeedsMapping = 6,
}
