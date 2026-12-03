using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

/// <summary>
/// The QuickBooks Online accounting API v3 over the host transport. Every request names
/// <see cref="IntuitEndpoints.MinorVersion"/>; every write carries the <c>requestid</c> query parameter.
/// </summary>
public sealed class QuickBooksApi : IQuickBooksApi
{
    /// <summary>The longest request id Intuit accepts outside a batch.</summary>
    public const int MaxRequestIdLength = 50;

    /// <summary>The longest vendor error code kept.</summary>
    private const int MaxVendorCodeLength = 16;

    /// <summary>The longest realm id accepted.</summary>
    private const int MaxRealmIdLength = 32;

    /// <summary>The sender.</summary>
    private readonly VendorHttp _http;

    /// <summary>The API origin, with a trailing slash.</summary>
    private readonly Uri _origin;

    /// <summary>Initializes the API.</summary>
    /// <param name="http">The sender.</param>
    /// <param name="origin">The API origin; <see cref="IntuitEndpoints.ApiOrigin"/> outside tests.</param>
    public QuickBooksApi(VendorHttp http, Uri origin)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(origin);

        _http = http;
        _origin = origin;
    }

    /// <summary>Tells whether a text is a realm id: 1 to 32 ASCII digits.</summary>
    /// <param name="realmId">The text.</param>
    /// <returns><see langword="true"/> for a realm id.</returns>
    public static bool IsRealmId([NotNullWhen(true)] string? realmId)
    {
        return realmId is { Length: > 0 and <= MaxRealmIdLength } && realmId.All(char.IsAsciiDigit);
    }

    /// <inheritdoc />
    public async Task<JsonObject?> QueryOneAsync(ApiSession session, QboEntity entity, string query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentException.ThrowIfNullOrEmpty(query);

        var uri = Build(session, "query", [new("query", query)]);
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        var root = await SendAsync(request, session, ct);

        return root["QueryResponse"]?[entity.Name] is JsonArray { Count: > 0 } list ? list[0] as JsonObject : null;
    }

    /// <inheritdoc />
    public async Task<JsonObject> ReadAsync(ApiSession session, QboEntity entity, string id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (!IsEntityId(id))
        {
            throw new ArgumentException("The id is not a QuickBooks id.", nameof(id));
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, Build(session, $"{entity.Path}/{id}", []));
        return Unwrap(await SendAsync(request, session, ct), entity);
    }

    /// <inheritdoc />
    public async Task<JsonObject> WriteAsync(
        ApiSession session, QboEntity entity, JsonObject body, string requestId, string? operation, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(body);
        if (string.IsNullOrEmpty(requestId) || requestId.Length > MaxRequestIdLength || !requestId.All(IsRequestIdChar))
        {
            throw new ArgumentException("The request id must be 1 to 50 letters, digits or hyphens.", nameof(requestId));
        }

        List<KeyValuePair<string, string>> query = [new("requestid", requestId)];
        if (operation is not null)
        {
            query.Add(new("operation", operation));
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, Build(session, entity.Path, query))
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        return Unwrap(await SendAsync(request, session, ct), entity);
    }

    /// <summary>Tells whether a text is a QuickBooks entity id: 1 to 32 ASCII digits.</summary>
    /// <param name="id">The text.</param>
    /// <returns><see langword="true"/> for an id.</returns>
    internal static bool IsEntityId([NotNullWhen(true)] string? id)
    {
        return IsRealmId(id);
    }

    /// <summary>Builds the address of a company resource.</summary>
    /// <param name="session">The session.</param>
    /// <param name="resource">The resource below the company.</param>
    /// <param name="query">The query parameters besides the minor version.</param>
    /// <returns>The absolute address.</returns>
    /// <exception cref="ArgumentException">Thrown when the realm id is not valid.</exception>
    private Uri Build(ApiSession session, string resource, IEnumerable<KeyValuePair<string, string>> query)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!IsRealmId(session.RealmId))
        {
            throw new ArgumentException("The realm id is not valid.", nameof(session));
        }

        var parameters = query.Append(new KeyValuePair<string, string>("minorversion", IntuitEndpoints.MinorVersion))
            .Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}");
        return new Uri(_origin, $"v3/company/{session.RealmId}/{resource}?{string.Join('&', parameters)}");
    }

    /// <summary>Sends an authorized request and reads the JSON answer.</summary>
    /// <param name="request">The request.</param>
    /// <param name="session">The session whose token authorizes it.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The JSON root.</returns>
    /// <exception cref="VendorException">Thrown for a failure status or an unreadable answer.</exception>
    private async Task<JsonObject> SendAsync(HttpRequestMessage request, ApiSession session, CancellationToken ct)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var (status, body, retryAfter) = await _http.SendAsync(request, ct);
        var root = Parse(body);
        if (status == HttpStatusCode.OK && root is not null && root["Fault"] is null)
        {
            return root;
        }

        var code = ReadFaultCode(root);
        throw status switch
        {
            HttpStatusCode.Unauthorized => new VendorException(VendorFault.Unauthorized, code),
            HttpStatusCode.TooManyRequests => new VendorException(VendorFault.Throttled, code, retryAfter),
            >= HttpStatusCode.InternalServerError => new VendorException(VendorFault.ServerError, code),
            HttpStatusCode.OK when root is null => new VendorException(VendorFault.InvalidReply),
            _ => new VendorException(VendorFault.Rejected, code),
        };
    }

    /// <summary>Parses a body as a JSON object.</summary>
    /// <param name="body">The body.</param>
    /// <returns>The object, or <see langword="null"/> when the body is not one.</returns>
    private static JsonObject? Parse(byte[] body)
    {
        if (body.Length == 0)
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(body) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Reads the first error code of a fault: <c>Fault.Error[0].code</c>. The message and detail are not kept.</summary>
    /// <param name="root">The answer.</param>
    /// <returns>The code when it is a short run of digits, otherwise <see langword="null"/>.</returns>
    private static string? ReadFaultCode(JsonObject? root)
    {
        var code = root?["Fault"]?["Error"] is JsonArray { Count: > 0 } errors
            && errors[0]?["code"] is JsonValue value
            && value.TryGetValue<string>(out var text)
                ? text
                : null;

        return code is { Length: > 0 and <= MaxVendorCodeLength } && code.All(char.IsAsciiDigit) ? code : null;
    }

    /// <summary>Takes the entity out of its wrapper.</summary>
    /// <param name="root">The answer.</param>
    /// <param name="entity">The entity.</param>
    /// <returns>The entity.</returns>
    /// <exception cref="VendorException">Thrown when the wrapper or its id is missing.</exception>
    private static JsonObject Unwrap(JsonObject root, QboEntity entity)
    {
        if (root[entity.Name] is JsonObject item && IsEntityId(QboFields.Text(item, QboFields.Id)))
        {
            return item;
        }

        throw new VendorException(VendorFault.InvalidReply);
    }

    /// <summary>Whether a character may appear in a request id.</summary>
    /// <param name="character">The character.</param>
    /// <returns><see langword="true"/> for an ASCII letter, digit or hyphen.</returns>
    private static bool IsRequestIdChar(char character)
    {
        return char.IsAsciiLetterOrDigit(character) || character == '-';
    }
}
