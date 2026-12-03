using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Connection;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Mapping;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>
/// Turns a failed step into a state and a stable error code. A failure whose outcome is unknown (QuickBooks not
/// reached, not connected, an unreadable answer) stays <see cref="SyncState.Pending"/>: the next attempt repeats the
/// write with the same request id. A refusal is <see cref="SyncState.Failed"/> until the operator fixes its cause, and a
/// missing mapping is <see cref="SyncState.NeedsMapping"/>.
/// </summary>
/// <param name="State">The state the record takes.</param>
/// <param name="Code">The error code.</param>
public sealed record SyncFailure(SyncState State, string Code)
{
    /// <summary>Classifies an exception of a sync step.</summary>
    /// <param name="exception">The exception.</param>
    /// <returns>The failure, or <see langword="null"/> when the exception is not a sync failure and must propagate.</returns>
    public static SyncFailure? From(Exception exception)
    {
        return exception switch
        {
            MappingMissingException missing => new SyncFailure(SyncState.NeedsMapping, missing.Code),
            NotConnectedException => new SyncFailure(SyncState.Pending, SyncErrors.NotConnected),
            VendorException { IsTransient: true } => new SyncFailure(SyncState.Pending, SyncErrors.VendorUnavailable),
            VendorException { Fault: VendorFault.InvalidReply } => new SyncFailure(SyncState.Pending, SyncErrors.VendorInvalidReply),
            VendorException vendor => new SyncFailure(
                SyncState.Failed,
                vendor.VendorCode is null ? SyncErrors.VendorRejectedPrefix : $"{SyncErrors.VendorRejectedPrefix}:{vendor.VendorCode}"),
            _ => null,
        };
    }
}
