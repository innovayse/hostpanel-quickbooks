using System.Text.Json;
using Hostpanel.Sdk.Plugins.Store;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>Keeps the <see cref="BackfillCheckpoint"/> in the plugin-wide store.</summary>
public sealed class BackfillStore
{
    /// <summary>The store key of the checkpoint.</summary>
    private const string Key = "backfill";

    /// <summary>The JSON options of the stored value.</summary>
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>The plugin-wide store.</summary>
    private readonly IPluginStore _store;

    /// <summary>Initializes the store.</summary>
    /// <param name="store">The plugin-wide store.</param>
    public BackfillStore(IPluginStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>Reads the checkpoint.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The checkpoint; an empty one when none is kept or the value cannot be read, which starts a full run.</returns>
    public async Task<BackfillCheckpoint> ReadAsync(CancellationToken ct)
    {
        var text = await _store.GetAsync(Key, ct);
        if (text is null)
        {
            return new BackfillCheckpoint();
        }

        try
        {
            return JsonSerializer.Deserialize<BackfillCheckpoint>(text, JsonOptions) ?? new BackfillCheckpoint();
        }
        catch (JsonException)
        {
            return new BackfillCheckpoint();
        }
    }

    /// <summary>Writes the checkpoint.</summary>
    /// <param name="checkpoint">The checkpoint.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when it is saved.</returns>
    public Task SaveAsync(BackfillCheckpoint checkpoint, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        return _store.SetAsync(Key, JsonSerializer.Serialize(checkpoint, JsonOptions), ct);
    }
}
