namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Connection;

/// <summary>How an OAuth redirect ended. Values start at 1; 0 is not an outcome.</summary>
public enum ConnectOutcome
{
    /// <summary>The company is connected and its tokens are kept.</summary>
    Connected = 1,

    /// <summary>The redirect is not one the plugin started (unknown, reused or expired state) or misses a value.</summary>
    InvalidRequest = 2,

    /// <summary>The operator declined access on Intuit's page.</summary>
    Declined = 3,

    /// <summary>Intuit refused the code or could not be reached.</summary>
    ExchangeFailed = 4,
}
