using System.Text.Json;
using Hostpanel.Sdk.Plugins.Store;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Mapping;

/// <summary>Keeps the operator's currency mappings in the plugin-wide store, as one value so a change is atomic.</summary>
public sealed class MappingStore
{
    /// <summary>The store key of the mappings.</summary>
    private const string Key = "currency-mappings";

    /// <summary>The JSON options of the stored value.</summary>
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>The plugin-wide store.</summary>
    private readonly IPluginStore _store;

    /// <summary>Initializes the store.</summary>
    /// <param name="store">The plugin-wide store.</param>
    public MappingStore(IPluginStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>Reads every mapping, ordered by currency.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The mappings; empty when none is set or the value cannot be read.</returns>
    public async Task<IReadOnlyList<CurrencyMapping>> ListAsync(CancellationToken ct)
    {
        var text = await _store.GetAsync(Key, ct);
        if (text is null)
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<CurrencyMapping>>(text, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Reads the mapping of one currency.</summary>
    /// <param name="currency">The currency, upper case.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The mapping, or <see langword="null"/> when the operator has not set one.</returns>
    public async Task<CurrencyMapping?> FindAsync(string currency, CancellationToken ct)
    {
        var all = await ListAsync(ct);
        return all.FirstOrDefault(mapping => string.Equals(mapping.Currency, currency, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Sets the mapping of a currency, replacing the one kept.</summary>
    /// <param name="mapping">The mapping.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when it is saved.</returns>
    public async Task SetAsync(CurrencyMapping mapping, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(mapping);

        var all = (await ListAsync(ct)).Where(existing => existing.Currency != mapping.Currency).Append(mapping);
        await SaveAsync(all, ct);
    }

    /// <summary>Removes the mapping of a currency.</summary>
    /// <param name="currency">The currency, upper case.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns><see langword="true"/> when one was removed.</returns>
    public async Task<bool> RemoveAsync(string currency, CancellationToken ct)
    {
        var all = await ListAsync(ct);
        var kept = all.Where(existing => existing.Currency != currency).ToList();
        if (kept.Count == all.Count)
        {
            return false;
        }

        await SaveAsync(kept, ct);
        return true;
    }

    /// <summary>Writes the mappings, ordered by currency.</summary>
    /// <param name="mappings">The mappings.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when they are saved.</returns>
    private Task SaveAsync(IEnumerable<CurrencyMapping> mappings, CancellationToken ct)
    {
        var ordered = mappings.OrderBy(mapping => mapping.Currency, StringComparer.Ordinal).ToList();
        return _store.SetAsync(Key, JsonSerializer.Serialize(ordered, JsonOptions), ct);
    }
}
