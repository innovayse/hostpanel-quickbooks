using System.Text.Json;
using System.Text.Json.Nodes;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Mapping;

/// <summary>Reads and validates a currency mapping from a request body.</summary>
public static class MappingInput
{
    /// <summary>The length of an ISO 4217 alpha code.</summary>
    private const int CurrencyLength = 3;

    /// <summary>The longest tax code id accepted.</summary>
    private const int MaxTaxCodeLength = 16;

    /// <summary>Tells whether a text is an ISO 4217 alpha code shape (three ASCII letters) and answers it upper case.</summary>
    /// <param name="text">The text.</param>
    /// <param name="currency">The code, upper case.</param>
    /// <returns><see langword="true"/> for three ASCII letters.</returns>
    public static bool TryReadCurrency(string? text, out string currency)
    {
        currency = string.Empty;
        if (text is not { Length: CurrencyLength } || !text.All(char.IsAsciiLetter))
        {
            return false;
        }

        currency = text.ToUpperInvariant();
        return true;
    }

    /// <summary>Reads a mapping for a currency from a JSON body.</summary>
    /// <param name="currency">The currency, already validated.</param>
    /// <param name="body">The body: <c>incomeItemId</c>, <c>depositAccountId</c> and optional <c>untaxedTaxCodeId</c>.</param>
    /// <returns>The mapping, or <see langword="null"/> when the body is invalid.</returns>
    public static CurrencyMapping? Read(string currency, ReadOnlyMemory<byte> body)
    {
        JsonObject? root;
        try
        {
            root = body.IsEmpty ? null : JsonNode.Parse(body.Span) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }

        if (root is null)
        {
            return null;
        }

        var item = ReadId(root, "incomeItemId");
        var account = ReadId(root, "depositAccountId");
        var taxText = ReadText(root, "untaxedTaxCodeId");
        var tax = string.IsNullOrEmpty(taxText) ? null : taxText;
        if (item is null || account is null || (tax is not null && !IsTaxCodeId(tax)))
        {
            return null;
        }

        return new CurrencyMapping { Currency = currency, IncomeItemId = item, DepositAccountId = account, UntaxedTaxCodeId = tax };
    }

    /// <summary>Reads a numeric QuickBooks id; a form may send it as text or as a number.</summary>
    /// <param name="root">The body.</param>
    /// <param name="name">The member.</param>
    /// <returns>The id, or <see langword="null"/> when it is missing or not an id.</returns>
    private static string? ReadId(JsonObject root, string name)
    {
        var text = ReadText(root, name);
        return QuickBooksApi.IsEntityId(text) ? text : null;
    }

    /// <summary>Reads a member as trimmed text, accepting a JSON string or integer.</summary>
    /// <param name="root">The body.</param>
    /// <param name="name">The member.</param>
    /// <returns>The text, or <see langword="null"/>.</returns>
    private static string? ReadText(JsonObject root, string name)
    {
        if (root[name] is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<string>(out var text))
        {
            return text.Trim();
        }

        return value.TryGetValue<long>(out var number) && number > 0 ? number.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// Tells whether a text is a tax code id. Most companies use numeric ids; a US company with automated sales tax uses
    /// <c>TAX</c> and <c>NON</c>, so short upper-case words are accepted too.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns><see langword="true"/> for 1 to 16 ASCII letters or digits.</returns>
    public static bool IsTaxCodeId(string text)
    {
        return text.Length is > 0 and <= MaxTaxCodeLength && text.All(char.IsAsciiLetterOrDigit);
    }
}
