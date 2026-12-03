namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

/// <summary>
/// A failed call to Intuit. The message is fixed per fault and never carries the request, a token or the vendor's
/// free text; <see cref="VendorCode"/> is the vendor's numeric error code, which is safe to show.
/// </summary>
public sealed class VendorException : Exception
{
    /// <summary>Initializes the exception.</summary>
    /// <param name="fault">Why the call failed.</param>
    /// <param name="vendorCode">The vendor's error code, or <see langword="null"/>.</param>
    /// <param name="retryAfter">How long Intuit asked the caller to wait before the next call, or <see langword="null"/>.</param>
    public VendorException(VendorFault fault, string? vendorCode = null, TimeSpan? retryAfter = null)
        : base($"The QuickBooks Online call failed ({fault}).")
    {
        Fault = fault;
        VendorCode = vendorCode;
        RetryAfter = retryAfter;
    }

    /// <summary>Gets how long Intuit asked the caller to wait (<c>Retry-After</c>), or <see langword="null"/>.</summary>
    public TimeSpan? RetryAfter { get; }

    /// <summary>Gets why the call failed.</summary>
    public VendorFault Fault { get; }

    /// <summary>Gets the vendor's error code (for example <c>6240</c>), or <see langword="null"/>.</summary>
    public string? VendorCode { get; }

    /// <summary>Gets whether the outcome of a write is unknown, so it must be retried with the same request id.</summary>
    public bool IsTransient => Fault is VendorFault.Unreachable or VendorFault.Throttled or VendorFault.ServerError;
}
