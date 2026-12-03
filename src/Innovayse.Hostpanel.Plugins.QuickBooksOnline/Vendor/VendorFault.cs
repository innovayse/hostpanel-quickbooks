namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

/// <summary>Why a call to Intuit failed. Values start at 1; 0 is not a fault.</summary>
public enum VendorFault
{
    /// <summary>Intuit could not be reached, or did not answer in time. The outcome of a write is unknown.</summary>
    Unreachable = 1,

    /// <summary>Intuit refused the access token (401). A refresh may help.</summary>
    Unauthorized = 2,

    /// <summary>Intuit refused the OAuth grant: the refresh token or code is invalid or expired; the operator must connect again.</summary>
    GrantRejected = 3,

    /// <summary>Intuit refused the request itself (a 4xx validation or business rule error).</summary>
    Rejected = 4,

    /// <summary>Intuit throttled the request (429).</summary>
    Throttled = 5,

    /// <summary>Intuit failed on its side (5xx). The outcome of a write is unknown.</summary>
    ServerError = 6,

    /// <summary>Intuit answered with a body the plugin could not read.</summary>
    InvalidReply = 7,
}
