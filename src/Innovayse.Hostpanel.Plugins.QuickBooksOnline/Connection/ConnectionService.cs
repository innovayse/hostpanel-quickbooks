using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Connection;

/// <summary>Connects and disconnects the operator's QuickBooks company through the OAuth 2.0 authorization code flow.</summary>
public sealed class ConnectionService
{
    /// <summary>The longest authorization code accepted.</summary>
    private const int MaxCodeLength = 2048;

    /// <summary>The kept connection.</summary>
    private readonly ConnectionStore _connections;

    /// <summary>The OAuth states.</summary>
    private readonly OAuthStateStore _states;

    /// <summary>The OAuth client.</summary>
    private readonly IIntuitOAuthClient _oauth;

    /// <summary>The OAuth client id.</summary>
    private readonly string _clientId;

    /// <summary>The registered redirect URI.</summary>
    private readonly Uri _redirectUri;

    /// <summary>The clock.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>The logger.</summary>
    private readonly ILogger _logger;

    /// <summary>Initializes the service.</summary>
    /// <param name="connections">The kept connection.</param>
    /// <param name="states">The OAuth states.</param>
    /// <param name="oauth">The OAuth client.</param>
    /// <param name="clientId">The OAuth client id.</param>
    /// <param name="redirectUri">The registered redirect URI.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public ConnectionService(
        ConnectionStore connections,
        OAuthStateStore states,
        IIntuitOAuthClient oauth,
        string clientId,
        Uri redirectUri,
        TimeProvider timeProvider,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(oauth);
        ArgumentException.ThrowIfNullOrEmpty(clientId);
        ArgumentNullException.ThrowIfNull(redirectUri);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _connections = connections;
        _states = states;
        _oauth = oauth;
        _clientId = clientId;
        _redirectUri = redirectUri;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Starts a connection: issues a state and builds the Intuit authorization address.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The address the operator opens.</returns>
    public async Task<Uri> StartAsync(CancellationToken ct)
    {
        var state = await _states.IssueAsync(ct);
        var query = string.Join(
            '&',
            new[]
            {
                ("client_id", _clientId),
                ("response_type", "code"),
                ("scope", IntuitEndpoints.AccountingScope),
                ("redirect_uri", _redirectUri.AbsoluteUri),
                ("state", state),
            }.Select(pair => $"{pair.Item1}={Uri.EscapeDataString(pair.Item2)}"));

        return new UriBuilder(IntuitEndpoints.Authorize) { Query = query }.Uri;
    }

    /// <summary>Completes a connection from the values of the OAuth redirect.</summary>
    /// <param name="code">The authorization code, or <see langword="null"/>.</param>
    /// <param name="state">The state, or <see langword="null"/>.</param>
    /// <param name="realmId">The company id, or <see langword="null"/>.</param>
    /// <param name="error">The OAuth error, or <see langword="null"/> when the operator granted access.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>How it ended.</returns>
    public async Task<ConnectOutcome> CompleteAsync(string? code, string? state, string? realmId, string? error, CancellationToken ct)
    {
        // The state is consumed first, whatever else the redirect says, so it can never be replayed.
        if (!await _states.ConsumeAsync(state, ct))
        {
            return ConnectOutcome.InvalidRequest;
        }

        if (error is not null)
        {
            return ConnectOutcome.Declined;
        }

        if (string.IsNullOrEmpty(code) || code.Length > MaxCodeLength || !QuickBooksApi.IsRealmId(realmId))
        {
            return ConnectOutcome.InvalidRequest;
        }

        TokenSet tokens;
        try
        {
            tokens = await _oauth.ExchangeCodeAsync(code, ct);
        }
        catch (VendorException exception)
        {
            _logger.LogWarning("QuickBooks Online refused the authorization code ({Fault})", exception.Fault);
            return ConnectOutcome.ExchangeFailed;
        }

        await _connections.SaveAsync(new ActiveConnection(realmId, tokens, _timeProvider.GetUtcNow()), ct);
        _logger.LogInformation("QuickBooks Online company connected");
        return ConnectOutcome.Connected;
    }

    /// <summary>Disconnects: revokes the refresh token at Intuit when it can, and always forgets the tokens.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the tokens are forgotten.</returns>
    public async Task DisconnectAsync(CancellationToken ct)
    {
        var connection = await _connections.ReadAsync(ct);
        if (connection is not null)
        {
            try
            {
                await _oauth.RevokeAsync(connection.Tokens.RefreshToken, ct);
            }
            catch (VendorException exception)
            {
                // Forgetting the tokens is what matters here; the operator can also remove the app in QuickBooks.
                _logger.LogWarning("QuickBooks Online did not confirm the token revocation ({Fault})", exception.Fault);
            }
        }

        await _connections.RemoveAsync(ct);
    }

    /// <summary>Reads the connection state for the admin page; never a token.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The view.</returns>
    public async Task<ConnectionView> DescribeAsync(CancellationToken ct)
    {
        var connection = await _connections.ReadAsync(ct);
        return connection is null
            ? new ConnectionView(false, null, null, null)
            : new ConnectionView(true, connection.RealmId, connection.ConnectedAt, connection.Tokens.RefreshExpiresAt);
    }
}
