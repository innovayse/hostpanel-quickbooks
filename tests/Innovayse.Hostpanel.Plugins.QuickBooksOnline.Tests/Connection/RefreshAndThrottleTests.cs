using System.Net;
using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Connection;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Endpoints;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;
using Microsoft.Extensions.Logging.Abstractions;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Connection;

/// <summary>
/// Refresh token rotation under concurrency, which refusals of the token endpoint end the connection, and how a 429 of
/// the accounting API is honored (<c>Retry-After</c>, one minute without it) without sending more calls meanwhile.
/// </summary>
public sealed class RefreshAndThrottleTests : IAsyncLifetime
{
    /// <summary>The plugin wired to the stub.</summary>
    private PluginHarness _harness = null!;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _harness = await PluginHarness.StartAsync();
        await _harness.MapUsdAsync();
        await _harness.MapVatAsync();
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        await _harness.DisposeAsync();
    }

    /// <summary>Calls that find the token expired at the same time refresh once, and all use the rotated token that was saved first.</summary>
    [Fact]
    public async Task ConcurrentCalls_RefreshOnceAndUseTheSavedRotatedToken()
    {
        await _harness.ConnectAsync(TimeSpan.FromMinutes(-1));
        var oauth = new CountingOAuth();
        using var session = new QuickBooksSession(_harness.Connections, oauth, _harness.Clock, NullLogger.Instance);

        var used = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => session.RunAsync(api => Task.FromResult(api.AccessToken), CancellationToken.None)));

        oauth.Refreshes.Should().Be(1);
        used.Should().OnlyContain(token => token == VendorReplies.RefreshedAccessToken);
        (await _harness.Connections.ReadAsync(CancellationToken.None))!.Tokens.RefreshToken.Should().Be(VendorReplies.RotatedRefreshToken);
    }

    /// <summary>The rotated refresh token is in the store before the new access token reaches a call.</summary>
    [Fact]
    public async Task RotatedRefreshToken_IsSavedBeforeTheNewAccessTokenIsUsed()
    {
        await _harness.ConnectAsync(TimeSpan.FromMinutes(-1));
        using var session = new QuickBooksSession(_harness.Connections, new CountingOAuth(), _harness.Clock, NullLogger.Instance);

        string? savedWhileCalling = null;
        await session.RunAsync(
            async _ =>
            {
                savedWhileCalling = (await _harness.Connections.ReadAsync(CancellationToken.None))!.Tokens.RefreshToken;
                return 0;
            },
            CancellationToken.None);

        savedWhileCalling.Should().Be(VendorReplies.RotatedRefreshToken);
    }

    /// <summary>A 400 of the token endpoint that is not <c>invalid_grant</c> is a refused request: the connection stays.</summary>
    [Fact]
    public async Task OtherTokenEndpointRefusal_KeepsTheConnection()
    {
        await _harness.ConnectAsync(TimeSpan.FromMinutes(-1));
        _harness.Host.Documents.Add(TestDocuments.Invoice());
        _harness.Server.Enqueue(new StubReply(HttpStatusCode.BadRequest, """{"error":"invalid_request"}"""));

        await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);

        (await _harness.Connections.ReadAsync(CancellationToken.None)).Should().NotBeNull();
    }

    /// <summary>A 429 with <c>Retry-After</c> stops further calls until the wait has passed, then the sync resumes with the same ids.</summary>
    [Fact]
    public async Task Throttled_HonorsRetryAfterAndSendsNothingMeanwhile()
    {
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
        _harness.Host.Documents.Add(TestDocuments.Invoice());
        _harness.Server.Enqueue(new StubReply(HttpStatusCode.TooManyRequests, string.Empty, RetryAfterSeconds: 30));

        await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);
        _harness.Clock.Advance(TimeSpan.FromSeconds(29));
        await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);

        _harness.Server.Requests.Should().ContainSingle("the second sync waits for Retry-After");
        (await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None))!.State.Should().Be(SyncState.Pending);

        _harness.Clock.Advance(TimeSpan.FromSeconds(2));
        _harness.Server.Enqueue(VendorReplies.CustomerCreated);
        _harness.Server.Enqueue(VendorReplies.EmptyQuery);
        _harness.Server.Enqueue(VendorReplies.InvoiceCreated);
        await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);

        (await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None))!.State.Should().Be(SyncState.Synced);
    }

    /// <summary>A 429 without <c>Retry-After</c> waits one minute, the length of Intuit's rate window.</summary>
    [Fact]
    public async Task Throttled_WithoutRetryAfter_WaitsOneMinute()
    {
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
        _harness.Host.Documents.Add(TestDocuments.Invoice());
        _harness.Server.Enqueue(new StubReply(HttpStatusCode.TooManyRequests, string.Empty));

        await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);
        _harness.Clock.Advance(TimeSpan.FromSeconds(59));
        await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);
        _harness.Server.Requests.Should().ContainSingle();

        _harness.Clock.Advance(TimeSpan.FromSeconds(2));
        await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);

        _harness.Server.Requests.Should().HaveCount(2);
    }

    /// <summary>An OAuth client that rotates both tokens, slowly, and counts how often it was asked.</summary>
    private sealed class CountingOAuth : IIntuitOAuthClient
    {
        /// <summary>The refreshes asked for.</summary>
        private int _refreshes;

        /// <summary>Gets how many refreshes were asked for.</summary>
        public int Refreshes => _refreshes;

        /// <inheritdoc />
        public Task<TokenSet> ExchangeCodeAsync(string code, CancellationToken ct)
        {
            throw new NotSupportedException();
        }

        /// <inheritdoc />
        public async Task<TokenSet> RefreshAsync(string refreshToken, CancellationToken ct)
        {
            Interlocked.Increment(ref _refreshes);
            await Task.Delay(50, ct);
            var now = new DateTimeOffset(2026, 3, 2, 10, 0, 0, TimeSpan.Zero);
            return new TokenSet(VendorReplies.RefreshedAccessToken, VendorReplies.RotatedRefreshToken, now.AddHours(1), now.AddDays(100));
        }

        /// <inheritdoc />
        public Task RevokeAsync(string refreshToken, CancellationToken ct)
        {
            throw new NotSupportedException();
        }
    }
}
