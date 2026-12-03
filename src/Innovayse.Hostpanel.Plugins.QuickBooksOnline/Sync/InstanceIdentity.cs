using System.Security.Cryptography;
using Hostpanel.Sdk.Plugins.Store;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>
/// A random id of this plugin installation, made once and kept in the plugin-wide store. It prefixes every request id,
/// so two panels connected to one QuickBooks company never share an idempotency key.
/// </summary>
public sealed class InstanceIdentity
{
    /// <summary>The store key of the id.</summary>
    private const string Key = "instance-id";

    /// <summary>The number of random bytes in the id.</summary>
    private const int IdBytes = 6;

    /// <summary>The length of the id in hex.</summary>
    private const int IdLength = IdBytes * 2;

    /// <summary>The plugin-wide store.</summary>
    private readonly IPluginStore _store;

    /// <summary>Initializes the identity.</summary>
    /// <param name="store">The plugin-wide store.</param>
    public InstanceIdentity(IPluginStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>Reads the id, making it on first use.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>Twelve lower-case hex characters.</returns>
    public async Task<string> GetAsync(CancellationToken ct)
    {
        var existing = await _store.GetAsync(Key, ct);
        if (IsId(existing))
        {
            return existing;
        }

        var made = Convert.ToHexString(RandomNumberGenerator.GetBytes(IdBytes)).ToLowerInvariant();
        if (_store is IPluginStoreAdvanced advanced)
        {
            // Two processes may make one at the same time; the first write wins and both use it.
            await advanced.SetIfAbsentAsync(Key, made, timeToLive: null, ct);
            var kept = await _store.GetAsync(Key, ct);
            return IsId(kept) ? kept : made;
        }

        await _store.SetAsync(Key, made, ct);
        return made;
    }

    /// <summary>Tells whether a value is an id.</summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> for twelve lower-case hex characters.</returns>
    private static bool IsId([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? value)
    {
        return value is { Length: IdLength } && value.All(char.IsAsciiHexDigitLower);
    }
}
