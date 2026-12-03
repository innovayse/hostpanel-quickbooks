using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Connection;

/// <summary>
/// Runs accounting API calls with a valid access token. It refreshes the token shortly before it expires, and once
/// more when Intuit answers 401, and stores the rotated refresh token before the new access token is used, so a crash
/// never leaves only a spent refresh token behind. A refused refresh removes the connection: the operator must connect
/// again, and nothing is reported as synced. When Intuit throttles a call (429, 500 requests a minute per company) the
/// session honors <c>Retry-After</c> (one minute when it is absent): until then it refuses further calls without sending
/// them, so a backfill or a burst of events never keeps hitting a closed door.
/// </summary>
public sealed class QuickBooksSession : IDisposable
{
    /// <summary>How long before its expiry an access token is refreshed.</summary>
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(5);

    /// <summary>The wait after a 429 that carried no <c>Retry-After</c>; Intuit's limit is per minute.</summary>
    private static readonly TimeSpan DefaultBackoff = TimeSpan.FromMinutes(1);

    /// <summary>The longest wait taken from <c>Retry-After</c>, so a bad header cannot stop the sync for long.</summary>
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(5);

    /// <summary>The kept connection.</summary>
    private readonly ConnectionStore _connections;

    /// <summary>The OAuth client.</summary>
    private readonly IIntuitOAuthClient _oauth;

    /// <summary>The clock.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>The logger.</summary>
    private readonly ILogger _logger;

    /// <summary>Lets one refresh run at a time in this process.</summary>
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    /// <summary>The UTC ticks before which no call is sent because Intuit throttled the last one; 0 when none.</summary>
    private long _throttledUntilTicks;

    /// <summary>Initializes the session.</summary>
    /// <param name="connections">The kept connection.</param>
    /// <param name="oauth">The OAuth client.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public QuickBooksSession(ConnectionStore connections, IIntuitOAuthClient oauth, TimeProvider timeProvider, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(oauth);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _connections = connections;
        _oauth = oauth;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Runs a call with a valid token, refreshing once and repeating the call when Intuit answers 401.</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="call">The call; it must be safe to repeat (a write carries its request id).</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The result of the call.</returns>
    /// <exception cref="NotConnectedException">Thrown when there is no usable connection.</exception>
    /// <exception cref="VendorException">
    /// Thrown when the call failed for another reason, or with <see cref="VendorFault.Throttled"/> (nothing sent) while
    /// Intuit's backoff runs.
    /// </exception>
    public async Task<T> RunAsync<T>(Func<ApiSession, Task<T>> call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);

        var wait = TimeSpan.FromTicks(Interlocked.Read(ref _throttledUntilTicks) - _timeProvider.GetUtcNow().UtcTicks);
        if (wait > TimeSpan.Zero)
        {
            throw new VendorException(VendorFault.Throttled, retryAfter: wait);
        }

        try
        {
            return await RunAuthorizedAsync(call, ct);
        }
        catch (VendorException exception) when (exception.Fault == VendorFault.Throttled)
        {
            var backoff = Min(exception.RetryAfter ?? DefaultBackoff, MaxBackoff);
            Interlocked.Exchange(ref _throttledUntilTicks, _timeProvider.GetUtcNow().Add(backoff).UtcTicks);
            throw;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _refreshGate.Dispose();
    }

    /// <summary>Runs a call with a valid token, refreshing once and repeating the call when Intuit answers 401.</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="call">The call.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The result of the call.</returns>
    private async Task<T> RunAuthorizedAsync<T>(Func<ApiSession, Task<T>> call, CancellationToken ct)
    {
        var connection = await ReadFreshAsync(ct);
        try
        {
            return await call(new ApiSession(connection.RealmId, connection.Tokens.AccessToken));
        }
        catch (VendorException exception) when (exception.Fault == VendorFault.Unauthorized)
        {
            var refreshed = await RefreshAsync(connection.Tokens.AccessToken, ct);
            return await call(new ApiSession(refreshed.RealmId, refreshed.Tokens.AccessToken));
        }
    }

    /// <summary>Takes the shorter of two waits.</summary>
    /// <param name="left">One wait.</param>
    /// <param name="right">The other wait.</param>
    /// <returns>The shorter one.</returns>
    private static TimeSpan Min(TimeSpan left, TimeSpan right)
    {
        return left < right ? left : right;
    }

    /// <summary>Reads the connection, refreshing the access token when it expires soon.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A connection whose access token is valid.</returns>
    /// <exception cref="NotConnectedException">Thrown when there is no usable connection.</exception>
    private async Task<ActiveConnection> ReadFreshAsync(CancellationToken ct)
    {
        var connection = await _connections.ReadAsync(ct) ?? throw new NotConnectedException();
        return connection.Tokens.AccessExpiresAt - RefreshMargin > _timeProvider.GetUtcNow()
            ? connection
            : await RefreshAsync(connection.Tokens.AccessToken, ct);
    }

    /// <summary>
    /// Refreshes the tokens unless another call already did since <paramref name="staleAccessToken"/> was read, and
    /// keeps the rotated refresh token.
    /// </summary>
    /// <param name="staleAccessToken">The access token that is expired or was refused.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The connection with new tokens.</returns>
    /// <exception cref="NotConnectedException">Thrown when there is no connection or Intuit refused the refresh token.</exception>
    private async Task<ActiveConnection> RefreshAsync(string staleAccessToken, CancellationToken ct)
    {
        await _refreshGate.WaitAsync(ct);
        try
        {
            var current = await _connections.ReadAsync(ct) ?? throw new NotConnectedException();
            if (!string.Equals(current.Tokens.AccessToken, staleAccessToken, StringComparison.Ordinal))
            {
                // Another call refreshed meanwhile; its tokens are the ones to use.
                return current;
            }

            TokenSet tokens;
            try
            {
                tokens = await _oauth.RefreshAsync(current.Tokens.RefreshToken, ct);
            }
            catch (VendorException exception) when (exception.Fault == VendorFault.GrantRejected)
            {
                // Another process may have rotated the token at the same moment; its result is in the store then.
                var latest = await _connections.ReadAsync(ct);
                if (latest is not null
                    && !string.Equals(latest.Tokens.RefreshToken, current.Tokens.RefreshToken, StringComparison.Ordinal))
                {
                    return latest;
                }

                _logger.LogWarning("QuickBooks Online refused the refresh token; the connection was removed");
                await _connections.RemoveAsync(ct);
                throw new NotConnectedException();
            }

            var refreshed = current with { Tokens = tokens };
            await _connections.SaveAsync(refreshed, ct);
            return refreshed;
        }
        finally
        {
            _refreshGate.Release();
        }
    }
}
