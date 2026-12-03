using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hostpanel.Sdk.Plugins.Endpoints;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Endpoints;

/// <summary>Reads the values the plugin takes from a call, refusing anything malformed.</summary>
public static class RequestReader
{
    /// <summary>Reads the verified client id of an admin client panel call: the slot context and route must agree.</summary>
    /// <param name="call">The call.</param>
    /// <param name="clientId">The client id.</param>
    /// <returns><see langword="true"/> when both name the same positive id.</returns>
    public static bool TryReadClientId(PluginCall call, out int clientId)
    {
        ArgumentNullException.ThrowIfNull(call);

        clientId = 0;
        return call.Context.TryGetValue(PluginRoutes.ClientIdKey, out var fromContext)
            && call.RouteValues.TryGetValue(PluginRoutes.ClientIdKey, out var fromRoute)
            && string.Equals(fromContext, fromRoute, StringComparison.Ordinal)
            && TryParseId(fromContext, out clientId);
    }

    /// <summary>Reads a positive integer member of a JSON body; a form may send it as text or as a number.</summary>
    /// <param name="body">The body.</param>
    /// <param name="name">The member.</param>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> when it is a positive integer.</returns>
    public static bool TryReadBodyId(ReadOnlyMemory<byte> body, string name, out int value)
    {
        value = 0;
        if (ReadBodyMember(body, name) is not JsonValue json)
        {
            return false;
        }

        if (json.TryGetValue<int>(out var number))
        {
            value = number;
            return number > 0;
        }

        return json.TryGetValue<string>(out var text) && TryParseId(text.Trim(), out value);
    }

    /// <summary>Reads a text member of a JSON body.</summary>
    /// <param name="body">The body.</param>
    /// <param name="name">The member.</param>
    /// <returns>The trimmed text, or <see langword="null"/>.</returns>
    public static string? ReadBodyText(ReadOnlyMemory<byte> body, string name)
    {
        return ReadBodyMember(body, name) is JsonValue json && json.TryGetValue<string>(out var text) ? text.Trim() : null;
    }

    /// <summary>Reads the single value of a query parameter.</summary>
    /// <param name="call">The call.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>The value, or <see langword="null"/> when absent or repeated.</returns>
    public static string? ReadQuery(PluginCall call, string name)
    {
        ArgumentNullException.ThrowIfNull(call);
        return call.Query.TryGetValue(name, out var values) && values.Count == 1 ? values[0] : null;
    }

    /// <summary>Reads the first value of a header, comparing names without regard to case.</summary>
    /// <param name="call">The call.</param>
    /// <param name="name">The header.</param>
    /// <returns>The value, or <see langword="null"/>.</returns>
    public static string? ReadHeader(PluginCall call, string name)
    {
        ArgumentNullException.ThrowIfNull(call);
        return call.Headers
            .Where(pair => string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            .SelectMany(pair => pair.Value)
            .FirstOrDefault();
    }

    /// <summary>Parses a positive integer id.</summary>
    /// <param name="text">The text.</param>
    /// <param name="id">The id.</param>
    /// <returns><see langword="true"/> for a positive integer.</returns>
    private static bool TryParseId(string? text, out int id)
    {
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;
    }

    /// <summary>Reads one member of a JSON object body.</summary>
    /// <param name="body">The body.</param>
    /// <param name="name">The member.</param>
    /// <returns>The member, or <see langword="null"/>.</returns>
    private static JsonNode? ReadBodyMember(ReadOnlyMemory<byte> body, string name)
    {
        if (body.IsEmpty)
        {
            return null;
        }

        try
        {
            return (JsonNode.Parse(body.Span) as JsonObject)?[name];
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
