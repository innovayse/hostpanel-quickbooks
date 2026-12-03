using System.Text.Json;
using Hostpanel.Sdk.Plugins.Store;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Security;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Connection;

/// <summary>
/// Keeps the one QuickBooks connection in the plugin-wide store, with both tokens encrypted. A value that cannot be
/// read (another client secret, a damaged value) reads as no connection, so the operator connects again.
/// </summary>
public sealed class ConnectionStore
{
    /// <summary>The store key of the connection.</summary>
    private const string Key = "connection";

    /// <summary>The JSON options of the stored value.</summary>
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>The plugin-wide store.</summary>
    private readonly IPluginStore _store;

    /// <summary>Encrypts and decrypts the tokens.</summary>
    private readonly TokenProtector _protector;

    /// <summary>Initializes the store.</summary>
    /// <param name="store">The plugin-wide store.</param>
    /// <param name="protector">Encrypts and decrypts the tokens.</param>
    public ConnectionStore(IPluginStore store, TokenProtector protector)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(protector);

        _store = store;
        _protector = protector;
    }

    /// <summary>Reads the connection.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The connection, or <see langword="null"/> when there is none or it cannot be read.</returns>
    public async Task<ActiveConnection?> ReadAsync(CancellationToken ct)
    {
        var text = await _store.GetAsync(Key, ct);
        if (text is null)
        {
            return null;
        }

        StoredConnection? stored;
        try
        {
            stored = JsonSerializer.Deserialize<StoredConnection>(text, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }

        if (stored is null || !QuickBooksApi.IsRealmId(stored.RealmId))
        {
            return null;
        }

        var access = _protector.TryUnprotect(stored.AccessToken);
        var refresh = _protector.TryUnprotect(stored.RefreshToken);
        if (access is null || refresh is null)
        {
            return null;
        }

        return new ActiveConnection(
            stored.RealmId,
            new TokenSet(access, refresh, stored.AccessExpiresAt, stored.RefreshExpiresAt),
            stored.ConnectedAt);
    }

    /// <summary>Writes the connection, replacing the one kept.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when it is saved.</returns>
    public Task SaveAsync(ActiveConnection connection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var stored = new StoredConnection
        {
            RealmId = connection.RealmId,
            AccessToken = _protector.Protect(connection.Tokens.AccessToken),
            RefreshToken = _protector.Protect(connection.Tokens.RefreshToken),
            AccessExpiresAt = connection.Tokens.AccessExpiresAt,
            RefreshExpiresAt = connection.Tokens.RefreshExpiresAt,
            ConnectedAt = connection.ConnectedAt,
        };
        return _store.SetAsync(Key, JsonSerializer.Serialize(stored, JsonOptions), ct);
    }

    /// <summary>Removes the connection.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when it is removed.</returns>
    public Task RemoveAsync(CancellationToken ct)
    {
        return _store.RemoveAsync(Key, ct);
    }
}
