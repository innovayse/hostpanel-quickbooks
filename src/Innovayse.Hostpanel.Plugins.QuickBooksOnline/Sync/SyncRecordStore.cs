using System.Globalization;
using System.Text.Json;
using Hostpanel.Sdk.Plugins.Store;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>
/// Reads and writes the sync records in the plugin-wide store. A billing event arrives without a call, so there is no
/// client-scoped store to use. The host allows only <see cref="PluginStoreLimits.MaxKeys"/> keys in that store, so records
/// are packed: the invoice records of <see cref="BucketSize"/> consecutive invoice ids share one key (<c>i{n}</c>), and the
/// client records of <see cref="BucketSize"/> consecutive client ids share another (<c>u{n}</c>). A write replaces the whole
/// key, so writes are serialised in this process; two host processes writing one key at the same moment can lose an update,
/// which the next sync of that invoice repairs (its QuickBooks documents are found again by number and request id).
/// </summary>
public sealed class SyncRecordStore
{
    /// <summary>How many consecutive ids share one stored key.</summary>
    public const int BucketSize = 50;

    /// <summary>The JSON options of the stored values.</summary>
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>The plugin-wide store.</summary>
    private readonly IPluginStore _store;

    /// <summary>Lets one read-modify-write of a key run at a time in this process.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Initializes the store.</summary>
    /// <param name="store">The plugin-wide store.</param>
    public SyncRecordStore(IPluginStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>Reads the record of a client.</summary>
    /// <param name="clientId">The panel client id.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The record, or <see langword="null"/>.</returns>
    public async Task<ClientRecord?> ReadClientAsync(int clientId, CancellationToken ct)
    {
        var bucket = await ReadBucketAsync<ClientRecord>(ClientKey(clientId), ct);
        return bucket.GetValueOrDefault(clientId);
    }

    /// <summary>Writes the record of a client, keeping the invoice ids already indexed.</summary>
    /// <param name="clientId">The panel client id.</param>
    /// <param name="change">Builds the new record from the current one (<see langword="null"/> when none exists).</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The record as saved.</returns>
    public async Task<ClientRecord> UpdateClientAsync(int clientId, Func<ClientRecord?, ClientRecord> change, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(change);

        await _gate.WaitAsync(ct);
        try
        {
            return await UpdateClientCoreAsync(clientId, change, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Reads the record of an invoice.</summary>
    /// <param name="invoiceId">The panel invoice id.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The record, or <see langword="null"/> when the invoice was never attempted.</returns>
    public async Task<InvoiceSyncRecord?> ReadInvoiceAsync(int invoiceId, CancellationToken ct)
    {
        var bucket = await ReadBucketAsync<InvoiceSyncRecord>(InvoiceKey(invoiceId), ct);
        return bucket.GetValueOrDefault(invoiceId);
    }

    /// <summary>Writes the record of an invoice and makes sure its client's index lists it.</summary>
    /// <param name="record">The record.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when it is saved.</returns>
    public async Task SaveInvoiceAsync(InvoiceSyncRecord record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);

        await _gate.WaitAsync(ct);
        try
        {
            var key = InvoiceKey(record.InvoiceId);
            var bucket = await ReadBucketAsync<InvoiceSyncRecord>(key, ct);
            bucket[record.InvoiceId] = record;
            await _store.SetAsync(key, JsonSerializer.Serialize(bucket, JsonOptions), ct);

            var client = await ReadClientAsync(record.ClientId, ct);
            if (client is null || !client.InvoiceIds.Contains(record.InvoiceId))
            {
                await UpdateClientCoreAsync(
                    record.ClientId,
                    current => (current ?? new ClientRecord()) with
                    {
                        InvoiceIds = [.. (current?.InvoiceIds ?? []).Append(record.InvoiceId).Order()],
                    },
                    ct);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Lists the invoice records of a client, lowest invoice id first.</summary>
    /// <param name="clientId">The panel client id.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The records.</returns>
    public async Task<IReadOnlyList<InvoiceSyncRecord>> ListInvoicesAsync(int clientId, CancellationToken ct)
    {
        var client = await ReadClientAsync(clientId, ct);
        List<InvoiceSyncRecord> records = [];
        foreach (var group in (client?.InvoiceIds ?? []).GroupBy(id => id / BucketSize))
        {
            var bucket = await ReadBucketAsync<InvoiceSyncRecord>(InvoiceKey(group.First()), ct);
            records.AddRange(group.Order().Select(id => bucket.GetValueOrDefault(id)).OfType<InvoiceSyncRecord>());
        }

        return records;
    }

    /// <summary>Applies a change to a client record; the caller holds the gate.</summary>
    /// <param name="clientId">The panel client id.</param>
    /// <param name="change">Builds the new record from the current one.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The record as saved.</returns>
    private async Task<ClientRecord> UpdateClientCoreAsync(int clientId, Func<ClientRecord?, ClientRecord> change, CancellationToken ct)
    {
        var key = ClientKey(clientId);
        var bucket = await ReadBucketAsync<ClientRecord>(key, ct);
        var updated = change(bucket.GetValueOrDefault(clientId));
        bucket[clientId] = updated;
        await _store.SetAsync(key, JsonSerializer.Serialize(bucket, JsonOptions), ct);
        return updated;
    }

    /// <summary>Builds the key of the bucket that holds a client.</summary>
    /// <param name="clientId">The panel client id.</param>
    /// <returns>The key.</returns>
    private static string ClientKey(int clientId)
    {
        return string.Create(CultureInfo.InvariantCulture, $"u{clientId / BucketSize}");
    }

    /// <summary>Builds the key of the bucket that holds an invoice.</summary>
    /// <param name="invoiceId">The panel invoice id.</param>
    /// <returns>The key.</returns>
    private static string InvoiceKey(int invoiceId)
    {
        return string.Create(CultureInfo.InvariantCulture, $"i{invoiceId / BucketSize}");
    }

    /// <summary>Reads and parses a bucket; an unreadable value reads as empty so the sync starts over safely.</summary>
    /// <typeparam name="T">The record type.</typeparam>
    /// <param name="key">The key.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The records by id.</returns>
    private async Task<Dictionary<int, T>> ReadBucketAsync<T>(string key, CancellationToken ct)
    {
        var text = await _store.GetAsync(key, ct);
        if (text is null)
        {
            return new();
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<int, T>>(text, JsonOptions) ?? new();
        }
        catch (JsonException)
        {
            return new();
        }
    }
}
