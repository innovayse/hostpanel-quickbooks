namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Mapping;

/// <summary>
/// What the operator set for one panel tax: the QuickBooks tax code a line carrying that tax is booked with. A panel tax
/// is identified by its name, its rate and the place it is due, the three values the panel puts on a tax line.
/// </summary>
public sealed record TaxMapping
{
    /// <summary>Gets the tax name as the panel writes it (for example <c>VAT</c>), compared without regard to case.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the rate in percent, for example <c>20</c>.</summary>
    public required decimal Rate { get; init; }

    /// <summary>Gets the jurisdiction (<c>DE</c> or <c>US-CA</c>, upper case), or <see langword="null"/> for a tax with none.</summary>
    public string? Jurisdiction { get; init; }

    /// <summary>Gets the id of the QuickBooks tax code.</summary>
    public required string TaxCodeId { get; init; }

    /// <summary>Tells whether this mapping is the one for a panel tax.</summary>
    /// <param name="name">The tax name.</param>
    /// <param name="rate">The rate in percent.</param>
    /// <param name="jurisdiction">The jurisdiction, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when name (any case), rate and jurisdiction (any case) are all equal.</returns>
    public bool Matches(string name, decimal rate, string? jurisdiction)
    {
        return string.Equals(Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)
            && Rate == rate
            && string.Equals(Normalize(Jurisdiction), Normalize(jurisdiction), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Treats a blank jurisdiction as none.</summary>
    /// <param name="jurisdiction">The jurisdiction.</param>
    /// <returns>The trimmed text, or an empty text when none.</returns>
    private static string Normalize(string? jurisdiction)
    {
        return jurisdiction?.Trim() ?? string.Empty;
    }
}
