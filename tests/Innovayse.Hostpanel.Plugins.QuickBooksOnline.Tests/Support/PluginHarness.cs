using System.Text;
using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Endpoints;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Host;
using Hostpanel.Sdk.Plugins.Store;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Connection;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Endpoints;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Mapping;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Security;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Settings;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;
using Microsoft.Extensions.Logging.Abstractions;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;

/// <summary>
/// The plugin wired to a <see cref="StubHttpServer"/> in place of both Intuit hosts (the token endpoint and the
/// accounting API), with in-memory stores and a manual clock.
/// </summary>
internal sealed class PluginHarness : IAsyncDisposable
{
    /// <summary>The panel client the calls act for.</summary>
    public const int ClientId = 7;

    /// <summary>The company id of the seeded connection.</summary>
    public const string RealmId = "9130354376524136";

    /// <summary>The client secret of the test settings; a test value, not a credential.</summary>
    public const string ClientSecret = "test-client-secret";

    /// <summary>The webhook verifier token of the test settings; a test value, not a credential.</summary>
    public const string VerifierToken = "test-verifier-token";

    /// <summary>The access token of the seeded connection.</summary>
    public const string SeededAccessToken = "seeded-access-token";

    /// <summary>The refresh token of the seeded connection.</summary>
    public const string SeededRefreshToken = "seeded-refresh-token";

    /// <summary>The path of the token endpoint on the stub.</summary>
    public const string TokenPath = "/oauth2/v1/tokens/bearer";

    /// <summary>Initializes the harness.</summary>
    /// <param name="server">The stub server.</param>
    private PluginHarness(StubHttpServer server)
    {
        Server = server;
        var settings = new QuickBooksSettings(
            "test-client-id", ClientSecret, new Uri("https://panel.example/oauth"), VerifierToken, QuickBooksEnvironment.Sandbox);
        var http = new VendorHttp(new StubTransport(), TimeProvider.System, TimeSpan.FromSeconds(5));
        var oauth = new IntuitOAuthClient(
            http,
            settings.ClientId,
            settings.ClientSecret,
            settings.RedirectUri,
            new Uri(server.BaseAddress, TokenPath.TrimStart('/')),
            new Uri(server.BaseAddress, "v2/oauth2/tokens/revoke"),
            Clock);
        Connections = new ConnectionStore(PluginStore, new TokenProtector(ClientSecret));
        Plugin = new QuickBooksOnlinePlugin(
            settings, PluginStore, oauth, new QuickBooksApi(http, server.BaseAddress), Clock, NullLogger.Instance);
    }

    /// <summary>Gets the stub in place of Intuit.</summary>
    public StubHttpServer Server { get; }

    /// <summary>Gets the clock.</summary>
    public ManualClock Clock { get; } = new();

    /// <summary>Gets the plugin-wide store.</summary>
    public InMemoryPluginStore PluginStore { get; } = new();

    /// <summary>Gets the client-scoped store of the client's admin calls; the plugin keeps nothing in it, so a billing event finds the same data.</summary>
    public InMemoryPluginStore ClientStore { get; } = new();

    /// <summary>Gets the host API of the admin calls, with the billing documents the test sets.</summary>
    public FakeHost Host { get; } = new();

    /// <summary>Gets the sync records, read as the plugin reads them.</summary>
    public SyncRecordStore Records => new(PluginStore);

    /// <summary>Gets the kept connection, read as the plugin reads it.</summary>
    public ConnectionStore Connections { get; }

    /// <summary>Gets the plugin.</summary>
    public QuickBooksOnlinePlugin Plugin { get; }

    /// <summary>Starts a harness.</summary>
    /// <returns>The harness.</returns>
    public static async Task<PluginHarness> StartAsync()
    {
        return new PluginHarness(await StubHttpServer.StartAsync());
    }

    /// <summary>Seeds a connection whose access token expires after <paramref name="accessLifetime"/>.</summary>
    /// <param name="accessLifetime">How long the access token stays valid; negative for an expired one.</param>
    /// <returns>A task that completes when it is saved.</returns>
    public Task ConnectAsync(TimeSpan accessLifetime)
    {
        var now = Clock.GetUtcNow();
        return Connections.SaveAsync(
            new ActiveConnection(
                RealmId,
                new TokenSet(SeededAccessToken, SeededRefreshToken, now.Add(accessLifetime), now.AddDays(100)),
                now),
            CancellationToken.None);
    }

    /// <summary>Maps USD to an item and a deposit account.</summary>
    /// <returns>A task that completes when it is saved.</returns>
    public Task MapUsdAsync()
    {
        return new MappingStore(PluginStore).SetAsync(
            new CurrencyMapping { Currency = "USD", IncomeItemId = "1", DepositAccountId = "4" }, CancellationToken.None);
    }

    /// <summary>Maps the VAT the test documents carry (20 % in DE) to tax code 5.</summary>
    /// <returns>A task that completes when it is saved.</returns>
    public Task MapVatAsync()
    {
        return new TaxMappingStore(PluginStore).SetAsync(
            new TaxMapping { Name = "VAT", Rate = 20m, Jurisdiction = "DE", TaxCodeId = "5" }, CancellationToken.None);
    }

    /// <summary>Delivers a billing event the way the host's outbox does.</summary>
    /// <param name="billingEvent">The event.</param>
    /// <returns>A task that completes when the plugin answered; it faults when the plugin asks the host to deliver again.</returns>
    public Task SendAsync(BillingDocumentEvent billingEvent)
    {
        return Plugin.OnBillingDocumentEventAsync(billingEvent, CancellationToken.None);
    }

    /// <summary>Runs an admin call that is not about a client (the admin page).</summary>
    /// <param name="route">The route template.</param>
    /// <param name="method">The method.</param>
    /// <param name="body">The JSON body, or <see langword="null"/>.</param>
    /// <param name="host">The host API of the call; the fake host with billing documents when <see langword="null"/>.</param>
    /// <returns>The reply.</returns>
    public Task<PluginReply> AdminCallAsync(string route, PluginRouteMethod method, string? body = null, IPluginHostApi? host = null)
    {
        return Plugin.HandleAsync(
            new PluginCall
            {
                Area = PluginArea.Admin,
                Method = method,
                Route = route,
                Language = "en",
                Caller = new PluginCaller { UserRef = "admin-1" },
                Host = host ?? Host,
                Store = PluginStore,
                Body = body is null ? ReadOnlyMemory<byte>.Empty : Encoding.UTF8.GetBytes(body),
                ContentType = body is null ? null : "application/json",
            },
            CancellationToken.None);
    }

    /// <summary>Runs an admin call on the client panel.</summary>
    /// <param name="route">The route template.</param>
    /// <param name="method">The method.</param>
    /// <param name="body">The JSON body, or <see langword="null"/>.</param>
    /// <returns>The reply.</returns>
    public Task<PluginReply> ClientCallAsync(string route, PluginRouteMethod method, string? body = null)
    {
        var id = ClientId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Plugin.HandleAsync(
            new PluginCall
            {
                Area = PluginArea.Admin,
                Method = method,
                Route = route,
                Language = "en",
                Caller = new PluginCaller { UserRef = "admin-1" },
                Host = Host,
                Store = ClientStore,
                RouteValues = new Dictionary<string, string> { [PluginRoutes.ClientIdKey] = id },
                Context = new Dictionary<string, string> { [PluginRoutes.ClientIdKey] = id },
                Body = body is null ? ReadOnlyMemory<byte>.Empty : Encoding.UTF8.GetBytes(body),
                ContentType = body is null ? null : "application/json",
            },
            CancellationToken.None);
    }

    /// <summary>Runs a callback call.</summary>
    /// <param name="route">The route template.</param>
    /// <param name="method">The method.</param>
    /// <param name="query">The query values.</param>
    /// <param name="headers">The headers.</param>
    /// <param name="body">The raw body.</param>
    /// <returns>The reply.</returns>
    public Task<PluginReply> CallbackAsync(
        string route,
        PluginRouteMethod method,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? query = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? headers = null,
        byte[]? body = null)
    {
        return Plugin.HandleAsync(
            new PluginCall
            {
                Area = PluginArea.Callback,
                Method = method,
                Route = route,
                Language = "en",
                Caller = new PluginCaller { UserRef = "anonymous" },
                Host = new PlainHost(),
                Store = PluginStore,
                Query = query ?? new Dictionary<string, IReadOnlyList<string>>(),
                Headers = headers ?? new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
                Body = body ?? ReadOnlyMemory<byte>.Empty,
            },
            CancellationToken.None);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        Plugin.Dispose();
        await Server.DisposeAsync();
    }
}
