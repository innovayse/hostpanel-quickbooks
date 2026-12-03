using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Mapping;

/// <summary>Reads and validates a tax mapping, or the key of one, from a request body.</summary>
public static class TaxMappingInput
{
    /// <summary>The longest tax name accepted.</summary>
    private const int MaxNameLength = 60;

    /// <summary>The highest rate accepted, in percent.</summary>
    private const decimal MaxRate = 100m;

    /// <summary>The longest jurisdiction: a country code, a hyphen and a three character region.</summary>
    private const int MaxJurisdictionLength = 6;

    /// <summary>Reads a mapping: <c>name</c>, <c>rate</c>, optional <c>jurisdiction</c> and <c>taxCodeId</c>.</summary>
    /// <param name="body">The JSON body.</param>
    /// <returns>The mapping, or <see langword="null"/> when the body is invalid.</returns>
    public static TaxMapping? Read(ReadOnlyMemory<byte> body)
    {
        var code = ReadMember(body, "taxCodeId")?.Trim();
        if (ReadKey(body) is not { } key || code is null || !MappingInput.IsTaxCodeId(code))
        {
            return null;
        }

        return new TaxMapping { Name = key.Name, Rate = key.Rate, Jurisdiction = key.Jurisdiction, TaxCodeId = code };
    }

    /// <summary>Reads the key of a mapping: <c>name</c>, <c>rate</c> and optional <c>jurisdiction</c>.</summary>
    /// <param name="body">The JSON body.</param>
    /// <returns>The key, or <see langword="null"/> when the body is invalid.</returns>
    public static TaxKey? ReadKey(ReadOnlyMemory<byte> body)
    {
        var name = ReadMember(body, "name")?.Trim();
        if (name is not { Length: > 0 and <= MaxNameLength } || name.Any(char.IsControl))
        {
            return null;
        }

        if (ReadMember(body, "rate") is not { } rateText
            || !decimal.TryParse(rateText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate)
            || rate is < 0 or > MaxRate)
        {
            return null;
        }

        var jurisdictionText = ReadMember(body, "jurisdiction")?.Trim();
        string? jurisdiction = null;
        if (!string.IsNullOrEmpty(jurisdictionText))
        {
            jurisdiction = jurisdictionText.ToUpperInvariant();
            if (!IsJurisdiction(jurisdiction))
            {
                return null;
            }
        }

        return new TaxKey(name, rate, jurisdiction);
    }

    /// <summary>Tells whether a text has the shape of a jurisdiction: <c>DE</c> or <c>US-CA</c>.</summary>
    /// <param name="text">The upper case text.</param>
    /// <returns><see langword="true"/> for two letters, optionally a hyphen and one to three letters or digits.</returns>
    private static bool IsJurisdiction(string text)
    {
        if (text.Length is < 2 or > MaxJurisdictionLength || !char.IsAsciiLetterUpper(text[0]) || !char.IsAsciiLetterUpper(text[1]))
        {
            return false;
        }

        return text.Length == 2 || (text.Length >= 4 && text[2] == '-' && text[3..].All(char.IsAsciiLetterOrDigit));
    }

    /// <summary>Reads a member as text, accepting a JSON string or number.</summary>
    /// <param name="body">The JSON body.</param>
    /// <param name="name">The member.</param>
    /// <returns>The text, or <see langword="null"/>.</returns>
    private static string? ReadMember(ReadOnlyMemory<byte> body, string name)
    {
        if (body.IsEmpty)
        {
            return null;
        }

        try
        {
            if ((JsonNode.Parse(body.Span) as JsonObject)?[name] is not JsonValue value)
            {
                return null;
            }

            if (value.TryGetValue<string>(out var text))
            {
                return text;
            }

            return value.TryGetValue<decimal>(out var number) ? number.ToString(CultureInfo.InvariantCulture) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The identity of a panel tax.</summary>
    /// <param name="Name">The tax name.</param>
    /// <param name="Rate">The rate in percent.</param>
    /// <param name="Jurisdiction">The jurisdiction, or <see langword="null"/>.</param>
    public sealed record TaxKey(string Name, decimal Rate, string? Jurisdiction);
}
