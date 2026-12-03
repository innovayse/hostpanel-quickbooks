using System.Net;
using System.Security.Cryptography;
using System.Text;
using Hostpanel.Sdk.Plugins.Endpoints;
using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Endpoints;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Connection;

/// <summary>The OAuth connect flow and the webhook route, through the plugin's routes.</summary>
public sealed class ConnectionFlowTests : IAsyncLifetime
{
    /// <summary>The plugin wired to the stub.</summary>
    private PluginHarness _harness = null!;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _harness = await PluginHarness.StartAsync();
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        await _harness.DisposeAsync();
    }

    /// <summary>A started connection completes once: the code is exchanged, the tokens kept, and the state cannot be replayed.</summary>
    [Fact]
    public async Task Callback_ConnectsOnceAndRefusesAReplay()
    {
        var state = await StartAsync();
        _harness.Server.Enqueue(VendorReplies.Token);
        var query = Query(("code", "AB11-code"), ("state", state), ("realmId", PluginHarness.RealmId));

        var first = await _harness.CallbackAsync(PluginRoutes.OAuthCallback, PluginRouteMethod.Get, query);
        var replay = await _harness.CallbackAsync(PluginRoutes.OAuthCallback, PluginRouteMethod.Get, query);

        first.Status.Should().Be(200);
        replay.Status.Should().Be(400);
        _harness.Server.Requests.Should().ContainSingle();
        _harness.Server.Requests[0].Body.Should().Contain("grant_type=authorization_code").And.Contain("code=AB11-code");
        var kept = await _harness.Connections.ReadAsync(CancellationToken.None);
        kept!.RealmId.Should().Be(PluginHarness.RealmId);
        kept.Tokens.RefreshToken.Should().Be(VendorReplies.RotatedRefreshToken);
    }

    /// <summary>A redirect with a state the plugin never issued, or an expired one, exchanges nothing.</summary>
    [Fact]
    public async Task Callback_WithUnknownOrExpiredState_ExchangesNothing()
    {
        var unknown = await _harness.CallbackAsync(
            PluginRoutes.OAuthCallback,
            PluginRouteMethod.Get,
            Query(("code", "x"), ("state", new string('a', 64)), ("realmId", PluginHarness.RealmId)));
        var state = await StartAsync();
        _harness.Clock.Advance(TimeSpan.FromMinutes(11));
        var expired = await _harness.CallbackAsync(
            PluginRoutes.OAuthCallback,
            PluginRouteMethod.Get,
            Query(("code", "x"), ("state", state), ("realmId", PluginHarness.RealmId)));

        unknown.Status.Should().Be(400);
        expired.Status.Should().Be(400);
        _harness.Server.Requests.Should().BeEmpty();
    }

    /// <summary>A webhook is acknowledged only with a valid signature.</summary>
    [Fact]
    public async Task Webhook_RequiresTheIntuitSignature()
    {
        var body = Encoding.UTF8.GetBytes("""{"eventNotifications":[{"realmId":"1","dataChangeEvent":{"entities":[]}}]}""");
        var signature = Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(PluginHarness.VerifierToken), body));

        var good = await _harness.CallbackAsync(
            PluginRoutes.Webhooks, PluginRouteMethod.Post, headers: Header("Intuit-Signature", signature), body: body);
        var bad = await _harness.CallbackAsync(
            PluginRoutes.Webhooks, PluginRouteMethod.Post, headers: Header("intuit-signature", "AAAA"), body: body);

        good.Status.Should().Be(200);
        bad.Status.Should().Be(403);
    }

    /// <summary>Starts a connection and reads the state from the Intuit address.</summary>
    /// <returns>The state.</returns>
    private async Task<string> StartAsync()
    {
        var reply = await _harness.Plugin.HandleAsync(
            new PluginCall
            {
                Area = PluginArea.Admin,
                Method = PluginRouteMethod.Post,
                Route = PluginRoutes.ConnectionStart,
                Language = "en",
                Caller = new PluginCaller { UserRef = "admin-1" },
                Host = new PlainHost(),
                Store = _harness.PluginStore,
            },
            CancellationToken.None);
        var url = new Uri(reply.Body.Should().BeOfType<ConnectionStartView>().Subject.Url);
        url.GetLeftPart(UriPartial.Path).Should().Be("https://appcenter.intuit.com/connect/oauth2");
        return url.Query.TrimStart('?').Split('&')
            .Select(pair => pair.Split('='))
            .Single(pair => pair[0] == "state")[1];
    }

    /// <summary>Builds a query map.</summary>
    /// <param name="values">The values.</param>
    /// <returns>The map.</returns>
    private static IReadOnlyDictionary<string, IReadOnlyList<string>> Query(params (string Name, string Value)[] values)
    {
        return values.ToDictionary(pair => pair.Name, pair => (IReadOnlyList<string>)[pair.Value]);
    }

    /// <summary>Builds a header map with one header.</summary>
    /// <param name="name">The header name.</param>
    /// <param name="value">The value.</param>
    /// <returns>The map.</returns>
    private static IReadOnlyDictionary<string, IReadOnlyList<string>> Header(string name, string value)
    {
        return new Dictionary<string, IReadOnlyList<string>> { [name] = [value] };
    }
}
