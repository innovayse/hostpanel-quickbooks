using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

/// <summary>
/// Calls the Intuit token endpoint with HTTP Basic client authentication (<c>client_secret_basic</c>, which the
/// discovery document lists) and a form body, as RFC 6749 sections 4.1.3 and 6 describe.
/// </summary>
public sealed class IntuitOAuthClient : IIntuitOAuthClient
{
    /// <summary>The longest token accepted from Intuit; a longer value is not a token.</summary>
    private const int MaxTokenLength = 4096;

    /// <summary>The longest lifetime accepted, in seconds (about 5 years), so a bad number cannot overflow a date.</summary>
    private const long MaxLifetimeSeconds = 5L * 366 * 24 * 3600;

    /// <summary>The sender.</summary>
    private readonly VendorHttp _http;

    /// <summary>The OAuth client id.</summary>
    private readonly string _clientId;

    /// <summary>The OAuth client secret.</summary>
    private readonly string _clientSecret;

    /// <summary>The redirect URI the code was issued for.</summary>
    private readonly Uri _redirectUri;

    /// <summary>The token endpoint.</summary>
    private readonly Uri _tokenEndpoint;

    /// <summary>The revocation endpoint.</summary>
    private readonly Uri _revokeEndpoint;

    /// <summary>The clock.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes the client.</summary>
    /// <param name="http">The sender.</param>
    /// <param name="clientId">The OAuth client id.</param>
    /// <param name="clientSecret">The OAuth client secret.</param>
    /// <param name="redirectUri">The registered redirect URI.</param>
    /// <param name="tokenEndpoint">The token endpoint; <see cref="IntuitEndpoints.Token"/> in production.</param>
    /// <param name="revokeEndpoint">The revocation endpoint; <see cref="IntuitEndpoints.Revoke"/> in production.</param>
    /// <param name="timeProvider">The clock.</param>
    public IntuitOAuthClient(
        VendorHttp http,
        string clientId,
        string clientSecret,
        Uri redirectUri,
        Uri tokenEndpoint,
        Uri revokeEndpoint,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentException.ThrowIfNullOrEmpty(clientId);
        ArgumentException.ThrowIfNullOrEmpty(clientSecret);
        ArgumentNullException.ThrowIfNull(redirectUri);
        ArgumentNullException.ThrowIfNull(tokenEndpoint);
        ArgumentNullException.ThrowIfNull(revokeEndpoint);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _http = http;
        _clientId = clientId;
        _clientSecret = clientSecret;
        _redirectUri = redirectUri;
        _tokenEndpoint = tokenEndpoint;
        _revokeEndpoint = revokeEndpoint;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public Task<TokenSet> ExchangeCodeAsync(string code, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(code);

        return RequestTokensAsync(
            [
                new("grant_type", "authorization_code"),
                new("code", code),
                new("redirect_uri", _redirectUri.AbsoluteUri),
            ],
            ct);
    }

    /// <inheritdoc />
    public Task<TokenSet> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(refreshToken);

        return RequestTokensAsync(
            [
                new("grant_type", "refresh_token"),
                new("refresh_token", refreshToken),
            ],
            ct);
    }

    /// <inheritdoc />
    public async Task RevokeAsync(string refreshToken, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(refreshToken);

        using var request = new HttpRequestMessage(HttpMethod.Post, _revokeEndpoint)
        {
            Content = JsonContent(new JsonObject { ["token"] = refreshToken }),
        };
        Authorize(request);

        var (status, _, _) = await _http.SendAsync(request, ct);
        if (status != HttpStatusCode.OK)
        {
            throw new VendorException(FaultOf(status));
        }
    }

    /// <summary>Posts a grant to the token endpoint and reads the tokens.</summary>
    /// <param name="form">The form fields.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The tokens.</returns>
    /// <exception cref="VendorException">Thrown when the grant was refused or the answer is unreadable.</exception>
    private async Task<TokenSet> RequestTokensAsync(IEnumerable<KeyValuePair<string, string>> form, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _tokenEndpoint)
        {
            Content = new FormUrlEncodedContent(form),
        };
        Authorize(request);

        var (status, body, retryAfter) = await _http.SendAsync(request, ct);
        if (status != HttpStatusCode.OK)
        {
            // RFC 6749 5.2: only error=invalid_grant means the grant is spent; another 400 (invalid_request,
            // unsupported_grant_type) is a refused request, and must not make the operator connect again.
            var fault = status == HttpStatusCode.BadRequest
                ? (IsInvalidGrant(body) ? VendorFault.GrantRejected : VendorFault.Rejected)
                : FaultOf(status);
            throw new VendorException(fault, retryAfter: retryAfter);
        }

        return ReadTokens(body);
    }

    /// <summary>Tells whether an error answer names <c>invalid_grant</c>; no other text of it is read.</summary>
    /// <param name="body">The body.</param>
    /// <returns><see langword="true"/> for an invalid or expired grant.</returns>
    private static bool IsInvalidGrant(byte[] body)
    {
        try
        {
            return JsonNode.Parse(body) is JsonObject { } root
                && root["error"] is JsonValue error
                && error.TryGetValue<string>(out var text)
                && string.Equals(text, "invalid_grant", StringComparison.Ordinal);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Reads a token answer.</summary>
    /// <param name="body">The body.</param>
    /// <returns>The tokens.</returns>
    /// <exception cref="VendorException">Thrown when a member is missing or invalid.</exception>
    private TokenSet ReadTokens(byte[] body)
    {
        JsonObject? root;
        try
        {
            root = JsonNode.Parse(body) as JsonObject;
        }
        catch (JsonException)
        {
            throw new VendorException(VendorFault.InvalidReply);
        }

        var access = ReadToken(root, "access_token");
        var refresh = ReadToken(root, "refresh_token");
        var now = _timeProvider.GetUtcNow();
        return new TokenSet(
            access,
            refresh,
            now.AddSeconds(ReadLifetime(root, "expires_in")),
            now.AddSeconds(ReadLifetime(root, "x_refresh_token_expires_in")));
    }

    /// <summary>Reads one token member.</summary>
    /// <param name="root">The answer.</param>
    /// <param name="name">The member.</param>
    /// <returns>The token.</returns>
    /// <exception cref="VendorException">Thrown when it is missing or not a token.</exception>
    private static string ReadToken(JsonObject? root, string name)
    {
        var value = root?[name] is JsonValue node && node.TryGetValue<string>(out var text) ? text : null;
        if (string.IsNullOrEmpty(value) || value.Length > MaxTokenLength)
        {
            throw new VendorException(VendorFault.InvalidReply);
        }

        return value;
    }

    /// <summary>Reads one lifetime member, in seconds.</summary>
    /// <param name="root">The answer.</param>
    /// <param name="name">The member.</param>
    /// <returns>The seconds.</returns>
    /// <exception cref="VendorException">Thrown when it is missing or out of range.</exception>
    private static long ReadLifetime(JsonObject? root, string name)
    {
        var seconds = root?[name] is JsonValue node && node.TryGetValue<long>(out var value) ? value : -1;
        if (seconds is <= 0 or > MaxLifetimeSeconds)
        {
            throw new VendorException(VendorFault.InvalidReply);
        }

        return seconds;
    }

    /// <summary>Sets the Basic client authentication header.</summary>
    /// <param name="request">The request.</param>
    private void Authorize(HttpRequestMessage request)
    {
        var pair = Encoding.UTF8.GetBytes($"{_clientId}:{_clientSecret}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(pair));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    /// <summary>Builds a JSON body.</summary>
    /// <param name="body">The document.</param>
    /// <returns>The content.</returns>
    private static StringContent JsonContent(JsonObject body)
    {
        return new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
    }

    /// <summary>Maps a failure status to a fault.</summary>
    /// <param name="status">The status.</param>
    /// <returns>The fault.</returns>
    private static VendorFault FaultOf(HttpStatusCode status)
    {
        return status switch
        {
            HttpStatusCode.Unauthorized => VendorFault.GrantRejected,
            HttpStatusCode.TooManyRequests => VendorFault.Throttled,
            >= HttpStatusCode.InternalServerError => VendorFault.ServerError,
            _ => VendorFault.Rejected,
        };
    }
}
