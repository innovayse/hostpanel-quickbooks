using System.Globalization;
using System.Security.Cryptography;
using Hostpanel.Sdk.Plugins.Store;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Connection;

/// <summary>
/// Issues and consumes the OAuth <c>state</c> values that bind a redirect to the connect request an operator started
/// (RFC 6749 section 10.12). A state is 32 random bytes, lives ten minutes and is accepted once.
/// </summary>
public sealed class OAuthStateStore
{
    /// <summary>The store key prefix of a state.</summary>
    private const string KeyPrefix = "oauth-state:";

    /// <summary>The number of random bytes in a state.</summary>
    private const int StateBytes = 32;

    /// <summary>The length of a state in hex.</summary>
    private const int StateLength = StateBytes * 2;

    /// <summary>How long a state is accepted.</summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>The plugin-wide store.</summary>
    private readonly IPluginStore _store;

    /// <summary>The clock.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes the store.</summary>
    /// <param name="store">The plugin-wide store.</param>
    /// <param name="timeProvider">The clock.</param>
    public OAuthStateStore(IPluginStore store, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _store = store;
        _timeProvider = timeProvider;
    }

    /// <summary>Issues a new state.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The state, lower-case hex.</returns>
    public async Task<string> IssueAsync(CancellationToken ct)
    {
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(StateBytes)).ToLowerInvariant();
        var expiresAt = _timeProvider.GetUtcNow().Add(Lifetime).ToString("O", CultureInfo.InvariantCulture);
        if (_store is IPluginStoreAdvanced advanced)
        {
            await advanced.SetAsync(KeyPrefix + state, expiresAt, Lifetime, ct);
        }
        else
        {
            await _store.SetAsync(KeyPrefix + state, expiresAt, ct);
        }

        return state;
    }

    /// <summary>Consumes a state: it is accepted only once, and only before it expires.</summary>
    /// <param name="state">The state from the redirect.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns><see langword="true"/> when the state was issued, unused and not expired.</returns>
    public async Task<bool> ConsumeAsync(string? state, CancellationToken ct)
    {
        if (state is not { Length: StateLength } || !state.All(char.IsAsciiHexDigitLower))
        {
            return false;
        }

        var key = KeyPrefix + state;
        var expiresText = await _store.GetAsync(key, ct);
        if (expiresText is null || !await _store.RemoveAsync(key, ct))
        {
            // Absent, or another request removed it first: either way it is not ours to use.
            return false;
        }

        return DateTimeOffset.TryParse(expiresText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expiresAt)
            && expiresAt > _timeProvider.GetUtcNow();
    }
}
