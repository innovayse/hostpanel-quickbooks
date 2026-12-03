namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Mapping;

/// <summary>
/// What the operator set for one panel currency: the QuickBooks records an invoice, payment and refund of that
/// currency are booked to. Every id is a QuickBooks id the operator reads in QuickBooks.
/// </summary>
public sealed record CurrencyMapping
{
    /// <summary>Gets the ISO 4217 alpha code, upper case.</summary>
    public required string Currency { get; init; }

    /// <summary>Gets the id of the service or non-inventory item whose income account an invoice line books to.</summary>
    public required string IncomeItemId { get; init; }

    /// <summary>Gets the id of the bank or undeposited funds account a payment is deposited to and a refund is paid from.</summary>
    public required string DepositAccountId { get; init; }

    /// <summary>
    /// Gets the id of the tax code set on a line that carries no tax (and on a refund line), or <see langword="null"/>
    /// to send none. A taxed line takes its code from the <see cref="TaxMapping"/> of its tax, never from here.
    /// </summary>
    public string? UntaxedTaxCodeId { get; init; }
}
