using Hostpanel.Sdk.Plugins.Accounting;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Mapping;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>
/// Picks the QuickBooks tax code of every line of a document from the operator's tax mappings. A tax without a mapping stops
/// the document: the plugin never guesses a code, because a wrong code is a wrong tax return.
/// </summary>
public static class TaxCodes
{
    /// <summary>Resolves the tax code of every line, in line order.</summary>
    /// <param name="document">The panel document.</param>
    /// <param name="currency">The mapping of the document's currency; its untaxed code is used for a line without tax.</param>
    /// <param name="taxMappings">The operator's tax mappings.</param>
    /// <returns>One tax code id per line; <see langword="null"/> for an untaxed line when no untaxed code is set.</returns>
    /// <exception cref="MappingMissingException">
    /// Thrown when a tax has no mapping, or the taxes of one line map to different QuickBooks tax codes.
    /// </exception>
    public static IReadOnlyList<string?> Resolve(BillingDocument document, CurrencyMapping currency, IReadOnlyList<TaxMapping> taxMappings)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(currency);
        ArgumentNullException.ThrowIfNull(taxMappings);

        List<string?> codes = [];
        foreach (var line in document.Lines)
        {
            if (line.Taxes.Count == 0)
            {
                codes.Add(currency.UntaxedTaxCodeId);
                continue;
            }

            HashSet<string> lineCodes = new(StringComparer.Ordinal);
            foreach (var tax in line.Taxes)
            {
                var mapping = taxMappings.FirstOrDefault(candidate => candidate.Matches(tax.Name, tax.Rate, tax.Jurisdiction))
                    ?? throw new MappingMissingException(SyncErrors.TaxNotMapped(tax.Name, tax.Rate, tax.Jurisdiction));
                lineCodes.Add(mapping.TaxCodeId);
            }

            // One QuickBooks code per line: a line with a state and a city tax needs one composite code that both are mapped to.
            codes.Add(lineCodes.Count == 1 ? lineCodes.Single() : throw new MappingMissingException(SyncErrors.TaxCodesDiffer));
        }

        return codes;
    }
}
