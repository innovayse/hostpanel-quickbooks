using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hostpanel.Sdk.Plugins.Store;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Security;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Webhooks;

/// <summary>
/// Receives Intuit webhook notifications. The signature is checked over the raw body before anything is parsed. The
/// sync is one way from the panel, so a notification changes nothing: the plugin records that QuickBooks reported
/// changes, so the operator can see it, and acknowledges. A body already handled is acknowledged again without effect.
/// </summary>
public sealed class WebhookReceiver
{
    /// <summary>The store key prefix of a handled body.</summary>
    private const string SeenKeyPrefix = "webhook:";

    /// <summary>The store key of the last notification summary.</summary>
    private const string LastKey = "webhook-last";

    /// <summary>How long a handled body is remembered.</summary>
    private static readonly TimeSpan SeenLifetime = TimeSpan.FromDays(1);

    /// <summary>The plugin-wide store.</summary>
    private readonly IPluginStore _store;

    /// <summary>The verifier token, or <see langword="null"/> when webhooks are off.</summary>
    private readonly string? _verifierToken;

    /// <summary>The clock.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>The logger.</summary>
    private readonly ILogger _logger;

    /// <summary>Initializes the receiver.</summary>
    /// <param name="store">The plugin-wide store.</param>
    /// <param name="verifierToken">The verifier token, or <see langword="null"/> when webhooks are off.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public WebhookReceiver(IPluginStore store, string? verifierToken, TimeProvider timeProvider, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _store = store;
        _verifierToken = verifierToken;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Handles one delivery.</summary>
    /// <param name="body">The raw body.</param>
    /// <param name="signature">The <c>intuit-signature</c> header, or <see langword="null"/>.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The outcome.</returns>
    public async Task<WebhookOutcome> ReceiveAsync(ReadOnlyMemory<byte> body, string? signature, CancellationToken ct)
    {
        if (_verifierToken is null)
        {
            return WebhookOutcome.Disabled;
        }

        if (!WebhookSignature.IsValid(body.Span, signature, _verifierToken))
        {
            _logger.LogWarning("A QuickBooks Online webhook with an invalid signature was refused");
            return WebhookOutcome.InvalidSignature;
        }

        var seenKey = SeenKeyPrefix + Convert.ToHexString(SHA256.HashData(body.Span)).ToLowerInvariant();
        if (!await MarkOnceAsync(seenKey, ct))
        {
            return WebhookOutcome.Duplicate;
        }

        var entities = CountEntities(body);
        var summary = new JsonObject
        {
            ["receivedAt"] = _timeProvider.GetUtcNow(),
            ["entities"] = entities,
        };
        await _store.SetAsync(LastKey, summary.ToJsonString(), ct);
        _logger.LogInformation("QuickBooks Online reported {EntityCount} changed entities", entities);
        return WebhookOutcome.Accepted;
    }

    /// <summary>Counts the changed entities of a notification: <c>eventNotifications[].dataChangeEvent.entities[]</c>.</summary>
    /// <param name="body">The body.</param>
    /// <returns>The count; 0 for a body that is not a notification.</returns>
    private static int CountEntities(ReadOnlyMemory<byte> body)
    {
        try
        {
            return JsonNode.Parse(body.Span)?["eventNotifications"] is JsonArray notifications
                ? notifications.Sum(notification =>
                    notification?["dataChangeEvent"]?["entities"] is JsonArray entities ? entities.Count : 0)
                : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    /// <summary>Marks a body handled; exactly one caller gets <see langword="true"/> when the store supports it.</summary>
    /// <param name="key">The marker key.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns><see langword="true"/> for the first delivery.</returns>
    private async Task<bool> MarkOnceAsync(string key, CancellationToken ct)
    {
        if (_store is IPluginStoreAdvanced advanced)
        {
            try
            {
                return await advanced.SetIfAbsentAsync(key, "1", SeenLifetime, ct);
            }
            catch (PluginStoreQuotaException)
            {
                // The store is full of markers: handle it again rather than drop it; handling twice is harmless.
                return true;
            }
        }

        // An older host: read then write. Handling a notification twice is harmless, it only records a summary.
        if (await _store.GetAsync(key, ct) is not null)
        {
            return false;
        }

        await _store.SetAsync(key, "1", ct);
        return true;
    }
}
