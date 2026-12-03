namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Connection;

/// <summary>No usable QuickBooks connection: never connected, disconnected, or the refresh token was refused.</summary>
public sealed class NotConnectedException : Exception
{
    /// <summary>Initializes the exception.</summary>
    public NotConnectedException()
        : base("QuickBooks Online is not connected.")
    {
    }
}
