namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

/// <summary>
/// One QuickBooks Online entity the plugin writes: the lower-case name of its resource path
/// (<c>/v3/company/{realmId}/{path}</c>) and the member its JSON is wrapped in.
/// </summary>
public sealed class QboEntity
{
    /// <summary>The customer entity.</summary>
    public static readonly QboEntity Customer = new("customer", "Customer");

    /// <summary>The invoice entity.</summary>
    public static readonly QboEntity Invoice = new("invoice", "Invoice");

    /// <summary>The payment entity.</summary>
    public static readonly QboEntity Payment = new("payment", "Payment");

    /// <summary>The refund receipt entity, money paid back to a customer.</summary>
    public static readonly QboEntity RefundReceipt = new("refundreceipt", "RefundReceipt");

    /// <summary>Initializes an entity.</summary>
    /// <param name="path">The resource path segment.</param>
    /// <param name="name">The JSON wrapper member and query entity name.</param>
    private QboEntity(string path, string name)
    {
        Path = path;
        Name = name;
    }

    /// <summary>Gets the resource path segment.</summary>
    public string Path { get; }

    /// <summary>Gets the JSON wrapper member and query entity name.</summary>
    public string Name { get; }
}
