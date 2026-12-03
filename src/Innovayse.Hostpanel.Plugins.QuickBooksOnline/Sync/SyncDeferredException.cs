namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>
/// Thrown to the host when a billing event could not be finished for a reason that may pass (QuickBooks not reached or not
/// connected), so the host's outbox delivers the same event again with its back-off. The retry repeats every write with the
/// same request id, so nothing is written twice.
/// </summary>
public sealed class SyncDeferredException : Exception
{
    /// <summary>Initializes the exception.</summary>
    /// <param name="code">The stable error code of the step that waits; it carries no client data.</param>
    public SyncDeferredException(string code)
        : base($"The QuickBooks Online sync is waiting: {code}.")
    {
        Code = code;
    }

    /// <summary>Gets the stable error code.</summary>
    public string Code { get; }
}
