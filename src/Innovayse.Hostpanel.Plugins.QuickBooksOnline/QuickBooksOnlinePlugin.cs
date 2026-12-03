using System.Text;
using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Endpoints;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Host;
using Hostpanel.Sdk.Plugins.Lifecycle;
using Hostpanel.Sdk.Plugins.Provisioning;
using Hostpanel.Sdk.Plugins.Store;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Connection;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Endpoints;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Mapping;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Security;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Settings;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Webhooks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline;

/// <summary>
/// The QuickBooks Online accounting sync, an <c>App</c> plugin. The host delivers every change of an invoice through
/// <see cref="OnBillingDocumentEventAsync"/> (the <c>accountingSync</c> capability). Admin routes connect the company
/// (OAuth 2.0), set the currency and tax mappings, run the backfill of what existed before, and show and run the sync of a
/// client from the client's admin panel; callback routes take the OAuth redirect and Intuit webhooks. The sync is one way
/// from the panel and never changes panel data.
/// </summary>
public sealed class QuickBooksOnlinePlugin : IPluginEndpoints, IAccountingSyncPlugin, IPluginStatus, IDisposable
{
    /// <summary>The status of an invalid request.</summary>
    private const int StatusBadRequest = 400;

    /// <summary>The status of a refused caller.</summary>
    private const int StatusForbidden = 403;

    /// <summary>The status of an unknown route or record.</summary>
    private const int StatusNotFound = 404;

    /// <summary>The status of a request the host cannot serve.</summary>
    private const int StatusNotImplemented = 501;

    /// <summary>The status of the acknowledgement of a callback.</summary>
    private const int StatusOk = 200;

    /// <summary>The deadline of one call to Intuit.</summary>
    private static readonly TimeSpan VendorTimeout = TimeSpan.FromSeconds(20);

    /// <summary>The media type of the plain answers of a callback.</summary>
    private const string PlainText = "text/plain; charset=utf-8";

    /// <summary>Connects and disconnects the company.</summary>
    private readonly ConnectionService _connection;

    /// <summary>The authorized API runner.</summary>
    private readonly QuickBooksSession _session;

    /// <summary>The currency mappings.</summary>
    private readonly MappingStore _mappings;

    /// <summary>The tax mappings.</summary>
    private readonly TaxMappingStore _taxMappings;

    /// <summary>The event, client and backfill entry point of the sync.</summary>
    private readonly ClientSync _clients;

    /// <summary>The backfill of what the panel had before the plugin was enabled.</summary>
    private readonly Backfill _backfill;

    /// <summary>The webhook receiver.</summary>
    private readonly WebhookReceiver _webhooks;

    /// <summary>Builds the plugin the way the host activates it.</summary>
    /// <param name="configuration">This plugin's settings only.</param>
    /// <param name="store">The plugin-wide store.</param>
    /// <param name="transport">The host transport, the only way the plugin reaches Intuit.</param>
    /// <param name="logger">The host logger.</param>
    /// <exception cref="InvalidOperationException">Thrown when a setting is missing or invalid.</exception>
    public QuickBooksOnlinePlugin(
        IConfiguration configuration,
        IPluginStore store,
        IPanelTransport transport,
        ILogger<QuickBooksOnlinePlugin> logger)
        : this(SettingsReader.Read(configuration), store, new VendorHttp(transport, TimeProvider.System, VendorTimeout), logger)
    {
    }

    /// <summary>Builds the plugin for the real Intuit endpoints.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="store">The plugin-wide store.</param>
    /// <param name="http">The sender.</param>
    /// <param name="logger">The logger.</param>
    private QuickBooksOnlinePlugin(QuickBooksSettings settings, IPluginStore store, VendorHttp http, ILogger logger)
        : this(
            settings,
            store,
            new IntuitOAuthClient(
                http,
                settings.ClientId,
                settings.ClientSecret,
                settings.RedirectUri,
                IntuitEndpoints.Token,
                IntuitEndpoints.Revoke,
                TimeProvider.System),
            new QuickBooksApi(http, IntuitEndpoints.ApiOrigin(settings.Environment)),
            TimeProvider.System,
            logger)
    {
    }

    /// <summary>Builds the plugin from its parts; tests use it with stub Intuit endpoints.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="store">The plugin-wide store.</param>
    /// <param name="oauth">The OAuth client.</param>
    /// <param name="api">The accounting API.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    internal QuickBooksOnlinePlugin(
        QuickBooksSettings settings,
        IPluginStore store,
        IIntuitOAuthClient oauth,
        IQuickBooksApi api,
        TimeProvider timeProvider,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(oauth);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        var connections = new ConnectionStore(store, new TokenProtector(settings.ClientSecret));
        _session = new QuickBooksSession(connections, oauth, timeProvider, logger);
        _connection = new ConnectionService(
            connections, new OAuthStateStore(store, timeProvider), oauth, settings.ClientId, settings.RedirectUri, timeProvider, logger);
        _mappings = new MappingStore(store);
        _taxMappings = new TaxMappingStore(store);
        var records = new SyncRecordStore(store);
        var invoices = new InvoiceSync(
            _session,
            api,
            new CustomerSync(_session, api, records),
            _mappings,
            _taxMappings,
            records,
            new InstanceIdentity(store),
            timeProvider,
            logger);
        _clients = new ClientSync(invoices, records, logger);
        _backfill = new Backfill(_clients, new BackfillStore(store), timeProvider, logger);
        _webhooks = new WebhookReceiver(store, settings.WebhookVerifierToken, timeProvider, logger);
    }

    /// <inheritdoc />
    public async Task<PluginReply> HandleAsync(PluginCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);

        return (call.Area, call.Method, call.Route) switch
        {
            (PluginArea.Admin, PluginRouteMethod.Get, PluginRoutes.Connection) => PluginReply.Json(await _connection.DescribeAsync(ct)),
            (PluginArea.Admin, PluginRouteMethod.Post, PluginRoutes.ConnectionStart) => await StartConnectionAsync(ct),
            (PluginArea.Admin, PluginRouteMethod.Post, PluginRoutes.ConnectionDisconnect) => await DisconnectAsync(ct),
            (PluginArea.Admin, PluginRouteMethod.Get, PluginRoutes.Mappings) => PluginReply.Json(new { items = await _mappings.ListAsync(ct) }),
            (PluginArea.Admin, PluginRouteMethod.Post, PluginRoutes.Mappings) => await SetMappingAsync(call, ct),
            (PluginArea.Admin, PluginRouteMethod.Post, PluginRoutes.MappingsRemove) => await RemoveMappingAsync(call, ct),
            (PluginArea.Admin, PluginRouteMethod.Get, PluginRoutes.TaxMappings) => PluginReply.Json(new { items = await _taxMappings.ListAsync(ct) }),
            (PluginArea.Admin, PluginRouteMethod.Post, PluginRoutes.TaxMappings) => await SetTaxMappingAsync(call, ct),
            (PluginArea.Admin, PluginRouteMethod.Post, PluginRoutes.TaxMappingsRemove) => await RemoveTaxMappingAsync(call, ct),
            (PluginArea.Admin, PluginRouteMethod.Get, PluginRoutes.Backfill) => await DescribeBackfillAsync(ct),
            (PluginArea.Admin, PluginRouteMethod.Post, PluginRoutes.Backfill) => await RunBackfillAsync(call, full: false, ct),
            (PluginArea.Admin, PluginRouteMethod.Post, PluginRoutes.BackfillFull) => await RunBackfillAsync(call, full: true, ct),
            (PluginArea.Admin, PluginRouteMethod.Get, PluginRoutes.ClientInvoices) => await DescribeClientAsync(call, ct),
            (PluginArea.Admin, PluginRouteMethod.Post, PluginRoutes.ClientSync) => await SyncClientAsync(call, onlyInvoice: false, ct),
            (PluginArea.Admin, PluginRouteMethod.Post, PluginRoutes.ClientRetry) => await SyncClientAsync(call, onlyInvoice: true, ct),
            (PluginArea.Callback, PluginRouteMethod.Get, PluginRoutes.OAuthCallback) => await CompleteConnectionAsync(call, ct),
            (PluginArea.Callback, PluginRouteMethod.Post, PluginRoutes.Webhooks) => await ReceiveWebhookAsync(call, ct),
            _ => PluginReply.Problem(StatusNotFound, ProblemCodes.RouteNotFound),
        };
    }

    /// <inheritdoc />
    public Task OnBillingDocumentEventAsync(BillingDocumentEvent billingEvent, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(billingEvent);
        return _clients.HandleEventAsync(billingEvent, ct);
    }

    /// <inheritdoc />
    public async Task<PluginStatusReport> GetStatusAsync(CancellationToken ct)
    {
        var connection = await _connection.DescribeAsync(ct);
        return connection.Connected
            ? new PluginStatusReport(PluginHealth.Healthy)
            : new PluginStatusReport(PluginHealth.Degraded, "QuickBooks Online is not connected.");
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _session.Dispose();
    }

    /// <summary>Starts a connection.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The Intuit address to open, under <c>url</c>.</returns>
    private async Task<PluginReply> StartConnectionAsync(CancellationToken ct)
    {
        var url = await _connection.StartAsync(ct);
        return PluginReply.Json(new ConnectionStartView(url.AbsoluteUri));
    }

    /// <summary>Disconnects.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>No content.</returns>
    private async Task<PluginReply> DisconnectAsync(CancellationToken ct)
    {
        await _connection.DisconnectAsync(ct);
        return PluginReply.NoContent();
    }

    /// <summary>Completes a connection from the OAuth redirect and answers a short plain page.</summary>
    /// <param name="call">The callback call.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A plain text answer; it never echoes a request value.</returns>
    private async Task<PluginReply> CompleteConnectionAsync(PluginCall call, CancellationToken ct)
    {
        var outcome = await _connection.CompleteAsync(
            RequestReader.ReadQuery(call, "code"),
            RequestReader.ReadQuery(call, "state"),
            RequestReader.ReadQuery(call, "realmId"),
            RequestReader.ReadQuery(call, "error"),
            ct);

        var (status, text) = outcome switch
        {
            ConnectOutcome.Connected => (StatusOk, "QuickBooks Online is connected. You can close this tab."),
            ConnectOutcome.Declined => (StatusOk, "Access to QuickBooks Online was not granted. You can close this tab."),
            ConnectOutcome.ExchangeFailed => (StatusOk, "QuickBooks Online did not confirm the connection. Start it again from the admin panel."),
            _ => (StatusBadRequest, "This link is not valid or has expired. Start the connection again from the admin panel."),
        };
        return PluginReply.Raw(status, Encoding.UTF8.GetBytes(text), PlainText);
    }

    /// <summary>Sets the mapping of a currency.</summary>
    /// <param name="call">The call; the body holds <c>currency</c>, <c>incomeItemId</c>, <c>depositAccountId</c> and optional <c>taxCodeId</c>.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The saved mapping, or a problem.</returns>
    private async Task<PluginReply> SetMappingAsync(PluginCall call, CancellationToken ct)
    {
        if (!MappingInput.TryReadCurrency(RequestReader.ReadBodyText(call.Body, "currency"), out var currency)
            || MappingInput.Read(currency, call.Body) is not { } mapping)
        {
            return PluginReply.Problem(StatusBadRequest, ProblemCodes.InvalidRequest);
        }

        await _mappings.SetAsync(mapping, ct);
        return PluginReply.Json(mapping);
    }

    /// <summary>Removes the mapping of a currency.</summary>
    /// <param name="call">The call; the body holds <c>currency</c>.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>No content, or a problem.</returns>
    private async Task<PluginReply> RemoveMappingAsync(PluginCall call, CancellationToken ct)
    {
        if (!MappingInput.TryReadCurrency(RequestReader.ReadBodyText(call.Body, "currency"), out var currency))
        {
            return PluginReply.Problem(StatusBadRequest, ProblemCodes.InvalidRequest);
        }

        return await _mappings.RemoveAsync(currency, ct)
            ? PluginReply.NoContent()
            : PluginReply.Problem(StatusNotFound, ProblemCodes.MappingNotFound);
    }

    /// <summary>Sets the mapping of a tax.</summary>
    /// <param name="call">The call; the body holds <c>name</c>, <c>rate</c>, <c>taxCodeId</c> and optional <c>jurisdiction</c>.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The saved mapping, or a problem.</returns>
    private async Task<PluginReply> SetTaxMappingAsync(PluginCall call, CancellationToken ct)
    {
        if (TaxMappingInput.Read(call.Body) is not { } mapping)
        {
            return PluginReply.Problem(StatusBadRequest, ProblemCodes.InvalidRequest);
        }

        await _taxMappings.SetAsync(mapping, ct);
        return PluginReply.Json(mapping);
    }

    /// <summary>Removes the mapping of a tax.</summary>
    /// <param name="call">The call; the body holds <c>name</c>, <c>rate</c> and optional <c>jurisdiction</c>.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>No content, or a problem.</returns>
    private async Task<PluginReply> RemoveTaxMappingAsync(PluginCall call, CancellationToken ct)
    {
        if (TaxMappingInput.ReadKey(call.Body) is not { } key)
        {
            return PluginReply.Problem(StatusBadRequest, ProblemCodes.InvalidRequest);
        }

        return await _taxMappings.RemoveAsync(key.Name, key.Rate, key.Jurisdiction, ct)
            ? PluginReply.NoContent()
            : PluginReply.Problem(StatusNotFound, ProblemCodes.TaxMappingNotFound);
    }

    /// <summary>Answers where the backfill stands.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The checkpoint, as <c>completedUpTo</c>, <c>inProgress</c> and <c>lastRunAt</c>.</returns>
    private async Task<PluginReply> DescribeBackfillAsync(CancellationToken ct)
    {
        var checkpoint = await _backfill.DescribeAsync(ct);
        return PluginReply.Json(new BackfillView(checkpoint.CompletedUpTo, checkpoint.RunStartedAt is not null, checkpoint.LastRunAt));
    }

    /// <summary>Runs, or resumes, the backfill through the host's billing documents API.</summary>
    /// <param name="call">The admin call.</param>
    /// <param name="full">Whether to read every invoice again from the start.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The report of this request, or a problem.</returns>
    private async Task<PluginReply> RunBackfillAsync(PluginCall call, bool full, CancellationToken ct)
    {
        if (call.Host is not IPluginHostBillingDocumentsApi documents)
        {
            return PluginReply.Problem(StatusNotImplemented, ProblemCodes.BillingDocumentsUnavailable);
        }

        try
        {
            return PluginReply.Json(await _backfill.RunAsync(documents, full, ct));
        }
        catch (PluginHostAccessException)
        {
            return PluginReply.Problem(StatusForbidden, ProblemCodes.BillingDocumentsNotAllowed);
        }
    }

    /// <summary>Lists the client's invoices with their sync state.</summary>
    /// <param name="call">The admin client panel call.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The rows, or a problem.</returns>
    private async Task<PluginReply> DescribeClientAsync(PluginCall call, CancellationToken ct)
    {
        if (!RequestReader.TryReadClientId(call, out var clientId))
        {
            return PluginReply.Problem(StatusForbidden, ProblemCodes.ClientMismatch);
        }

        return PluginReply.Json(new { items = await _clients.DescribeAsync(clientId, ct) });
    }

    /// <summary>Syncs the client, or retries one of its invoices, reading them from the panel.</summary>
    /// <param name="call">The admin client panel call; a retry body holds <c>invoiceId</c>.</param>
    /// <param name="onlyInvoice">Whether this is a retry of one invoice.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The report, or a problem.</returns>
    private async Task<PluginReply> SyncClientAsync(PluginCall call, bool onlyInvoice, CancellationToken ct)
    {
        if (!RequestReader.TryReadClientId(call, out var clientId))
        {
            return PluginReply.Problem(StatusForbidden, ProblemCodes.ClientMismatch);
        }

        int? invoiceId = null;
        if (onlyInvoice)
        {
            if (!RequestReader.TryReadBodyId(call.Body, "invoiceId", out var id))
            {
                return PluginReply.Problem(StatusBadRequest, ProblemCodes.InvalidRequest);
            }

            invoiceId = id;
        }

        if (call.Host is not IPluginHostBillingDocumentsApi documents)
        {
            return PluginReply.Problem(StatusNotImplemented, ProblemCodes.BillingDocumentsUnavailable);
        }

        try
        {
            var report = await _clients.SyncClientAsync(clientId, documents, invoiceId, ct);
            return report is null
                ? PluginReply.Problem(StatusNotFound, ProblemCodes.InvoiceNotFound)
                : PluginReply.Json(report);
        }
        catch (PluginHostAccessException)
        {
            return PluginReply.Problem(StatusForbidden, ProblemCodes.BillingDocumentsNotAllowed);
        }
    }

    /// <summary>Receives an Intuit webhook.</summary>
    /// <param name="call">The callback call.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>200 when taken, a problem otherwise.</returns>
    private async Task<PluginReply> ReceiveWebhookAsync(PluginCall call, CancellationToken ct)
    {
        var outcome = await _webhooks.ReceiveAsync(call.Body, RequestReader.ReadHeader(call, WebhookSignature.HeaderName), ct);
        return outcome switch
        {
            WebhookOutcome.Accepted or WebhookOutcome.Duplicate => PluginReply.Raw(StatusOk, ReadOnlyMemory<byte>.Empty, PlainText),
            WebhookOutcome.Disabled => PluginReply.Problem(StatusNotFound, ProblemCodes.WebhooksDisabled),
            _ => PluginReply.Problem(StatusForbidden, ProblemCodes.InvalidSignature),
        };
    }
}
