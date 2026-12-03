using System.Text.Json.Nodes;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

/// <summary>The QuickBooks Online member names the plugin reads, and a safe reader for text members.</summary>
public static class QboFields
{
    /// <summary>The entity id member.</summary>
    public const string Id = "Id";

    /// <summary>The optimistic concurrency member an update must echo.</summary>
    public const string SyncToken = "SyncToken";

    /// <summary>The longest text member value read.</summary>
    private const int MaxTextLength = 256;

    /// <summary>Reads a text member of an entity.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="name">The member.</param>
    /// <returns>The text, or <see langword="null"/> when absent, not text or too long.</returns>
    public static string? Text(JsonObject entity, string name)
    {
        ArgumentNullException.ThrowIfNull(entity);

        return entity[name] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length <= MaxTextLength
            ? text
            : null;
    }
}
