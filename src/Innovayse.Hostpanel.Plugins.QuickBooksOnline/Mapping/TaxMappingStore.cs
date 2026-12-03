using System.Text.Json;
using Hostpanel.Sdk.Plugins.Store;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Mapping;

/// <summary>Keeps the operator's tax mappings in the plugin-wide store, as one value so a change is atomic.</summary>
public sealed class TaxMappingStore
{
    /// <summary>The store key of the mappings.</summary>
    private const string Key = "tax-mappings";

    /// <summary>The JSON options of the stored value.</summary>
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>The plugin-wide store.</summary>
    private readonly IPluginStore _store;

    /// <summary>Initializes the store.</summary>
    /// <param name="store">The plugin-wide store.</param>
    public TaxMappingStore(IPluginStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>Reads every mapping, ordered by name, rate and jurisdiction.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The mappings; empty when none is set or the value cannot be read.</returns>
    public async Task<IReadOnlyList<TaxMapping>> ListAsync(CancellationToken ct)
    {
        var text = await _store.GetAsync(Key, ct);
        if (text is null)
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<TaxMapping>>(text, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Sets the mapping of a tax, replacing the one kept for the same name, rate and jurisdiction.</summary>
    /// <param name="mapping">The mapping.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when it is saved.</returns>
    public async Task SetAsync(TaxMapping mapping, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(mapping);

        var all = (await ListAsync(ct))
            .Where(existing => !existing.Matches(mapping.Name, mapping.Rate, mapping.Jurisdiction))
            .Append(mapping);
        await SaveAsync(all, ct);
    }

    /// <summary>Removes the mapping of a tax.</summary>
    /// <param name="name">The tax name.</param>
    /// <param name="rate">The rate in percent.</param>
    /// <param name="jurisdiction">The jurisdiction, or <see langword="null"/>.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns><see langword="true"/> when one was removed.</returns>
    public async Task<bool> RemoveAsync(string name, decimal rate, string? jurisdiction, CancellationToken ct)
    {
        var all = await ListAsync(ct);
        var kept = all.Where(existing => !existing.Matches(name, rate, jurisdiction)).ToList();
        if (kept.Count == all.Count)
        {
            return false;
        }

        await SaveAsync(kept, ct);
        return true;
    }

    /// <summary>Writes the mappings, ordered.</summary>
    /// <param name="mappings">The mappings.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when they are saved.</returns>
    private Task SaveAsync(IEnumerable<TaxMapping> mappings, CancellationToken ct)
    {
        var ordered = mappings
            .OrderBy(mapping => mapping.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(mapping => mapping.Rate)
            .ThenBy(mapping => mapping.Jurisdiction, StringComparer.Ordinal)
            .ToList();
        return _store.SetAsync(Key, JsonSerializer.Serialize(ordered, JsonOptions), ct);
    }
}
