using System.Net;
using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Endpoints;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Sync;

/// <summary>
/// The sync of a client through the plugin's admin routes, which read the client's invoices from the host's billing
/// documents API, against a stub Intuit that replays documented answers: a first sync, a repeated sync, an expired token, a
/// vendor error, an unreachable vendor, a missing mapping and a retry of one invoice.
/// </summary>
public sealed class ClientSyncTests : IAsyncLifetime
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

    /// <summary>A first sync of a paid invoice creates the customer, the invoice and the payment, each with its request id.</summary>
    [Fact]
    public async Task FirstSync_CreatesCustomerInvoiceAndPayment()
    {
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
        _harness.Host.Documents.Add(PaidInvoice());
        EnqueueFirstSync();

        var reply = await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);

        reply.Body.Should().Be(new ClientSyncReport(null, 1, 0, 0));
        var requests = _harness.Server.Requests;
        requests.Select(request => request.PathAndQuery.Split('?')[0]).Should().Equal(
            $"/v3/company/{PluginHarness.RealmId}/customer",
            $"/v3/company/{PluginHarness.RealmId}/query",
            $"/v3/company/{PluginHarness.RealmId}/invoice",
            $"/v3/company/{PluginHarness.RealmId}/payment");
        requests.Where(request => request.Method == "POST").Should().OnlyContain(request => request.PathAndQuery.Contains("requestid=hp"));
        requests.Should().OnlyContain(request => request.Authorization == "Bearer " + PluginHarness.SeededAccessToken);
        requests[2].Body.Should().Contain("\"DocNumber\":\"HP-1001\"");
        requests[3].Body.Should().Contain($"\"TxnId\":\"{VendorReplies.InvoiceId}\"");

        var record = await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None);
        record!.State.Should().Be(SyncState.Synced);
        record.QboInvoiceId.Should().Be(VendorReplies.InvoiceId);
        record.Payments[501].Should().Be("163");
    }

    /// <summary>The records live in the plugin-wide store, so a billing event (which has no call) finds what an admin sync wrote.</summary>
    [Fact]
    public async Task Records_AreKeptInThePluginWideStoreOnly()
    {
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
        _harness.Host.Documents.Add(PaidInvoice());
        EnqueueFirstSync();

        await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);

        (await _harness.ClientStore.ListKeysAsync(string.Empty, 10, CancellationToken.None)).Should().BeEmpty();
        (await _harness.PluginStore.GetAsync("i20", CancellationToken.None)).Should().NotBeNull();
        (await _harness.PluginStore.GetAsync("u0", CancellationToken.None)).Should().NotBeNull();
    }

    /// <summary>A client with more invoices than the host's 50 most recent is read in full, page after page.</summary>
    [Fact]
    public async Task Sync_ReadsEveryInvoiceOfTheClientNotOnlyTheRecentOnes()
    {
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
        for (var id = 2001; id <= 2060; id++)
        {
            _harness.Host.Documents.Add(TestDocuments.Invoice(id: id, status: BillingDocumentStatus.Voided));
        }

        _harness.Host.Documents.Add(TestDocuments.Invoice(id: 2100, clientId: 99, status: BillingDocumentStatus.Voided));
        _harness.Host.PageLimit = 25;

        var reply = await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);

        reply.Body.Should().Be(new ClientSyncReport(null, 60, 0, 0));
        _harness.Host.Queries.Should().HaveCount(3);
        (await _harness.Records.ListInvoicesAsync(TestDocuments.ClientId, CancellationToken.None)).Should().HaveCount(60);
        (await _harness.Records.ReadInvoiceAsync(2100, CancellationToken.None)).Should().BeNull("another client's invoice is never taken");
    }

    /// <summary>A repeated sync of an unchanged client sends nothing, so no second invoice or payment can be made.</summary>
    [Fact]
    public async Task RepeatedSync_WritesNothingTwice()
    {
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
        _harness.Host.Documents.Add(PaidInvoice());
        EnqueueFirstSync();
        await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);
        var sent = _harness.Server.Requests.Count;

        var reply = await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);

        reply.Body.Should().Be(new ClientSyncReport(null, 1, 0, 0));
        _harness.Server.Requests.Should().HaveCount(sent);
    }

    /// <summary>The table of the client's panel lists the invoices from the sync records, newest first.</summary>
    [Fact]
    public async Task Describe_ListsTheClientsInvoicesWithTheirState()
    {
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
        _harness.Host.Documents.Add(PaidInvoice());
        EnqueueFirstSync();
        await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);

        var reply = await _harness.ClientCallAsync(PluginRoutes.ClientInvoices, PluginRouteMethod.Get);

        reply.Status.Should().Be(200);
        var rows = (IReadOnlyList<InvoiceStatusRow>)reply.Body!.GetType().GetProperty("items")!.GetValue(reply.Body)!;
        rows.Should().ContainSingle().Which.Should().Be(
            new InvoiceStatusRow(
                TestDocuments.InvoiceId,
                120m,
                "USD",
                "settled",
                "synced",
                VendorReplies.InvoiceId,
                null,
                (await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None))!.LastAttemptAt));
    }

    /// <summary>A retry after a lost answer repeats the write with the same request id, so QuickBooks returns the first result.</summary>
    [Fact]
    public async Task RetryAfterUnknownOutcome_ReusesTheRequestId()
    {
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
        _harness.Host.Documents.Add(TestDocuments.Invoice());
        _harness.Server.Enqueue(VendorReplies.CustomerCreated);
        _harness.Server.Enqueue(VendorReplies.EmptyQuery);
        _harness.Server.Enqueue(new StubReply(HttpStatusCode.ServiceUnavailable, string.Empty));
        await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);
        (await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None))!.State.Should().Be(SyncState.Pending);

        _harness.Server.Enqueue(VendorReplies.EmptyQuery);
        _harness.Server.Enqueue(VendorReplies.InvoiceCreated);
        var reply = await _harness.ClientCallAsync(
            PluginRoutes.ClientRetry, PluginRouteMethod.Post, $"{{\"invoiceId\":\"{TestDocuments.InvoiceId}\"}}");

        reply.Body.Should().Be(new ClientSyncReport(null, 1, 0, 0));
        var creates = _harness.Server.Requests.Where(request => request.PathAndQuery.Contains("/invoice?")).ToList();
        creates.Should().HaveCount(2);
        RequestIdOf(creates[0]).Should().Be(RequestIdOf(creates[1]));
    }

    /// <summary>A retry of one invoice stops reading at its id and syncs only that invoice.</summary>
    [Fact]
    public async Task Retry_ReadsUpToTheInvoiceOnly()
    {
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
        _harness.Host.Documents.Add(TestDocuments.Invoice(id: 1001, status: BillingDocumentStatus.Voided));
        _harness.Host.Documents.Add(TestDocuments.Invoice(id: 1002, status: BillingDocumentStatus.Voided));
        _harness.Host.Documents.Add(TestDocuments.Invoice(id: 1003, status: BillingDocumentStatus.Voided));
        _harness.Host.PageLimit = 1;

        var reply = await _harness.ClientCallAsync(PluginRoutes.ClientRetry, PluginRouteMethod.Post, "{\"invoiceId\":\"1002\"}");

        reply.Body.Should().Be(new ClientSyncReport(null, 1, 0, 0));
        _harness.Host.Queries.Should().HaveCount(2, "the scan stops at the invoice");
        (await _harness.Records.ReadInvoiceAsync(1002, CancellationToken.None)).Should().NotBeNull();
        (await _harness.Records.ReadInvoiceAsync(1001, CancellationToken.None)).Should().BeNull();
        (await _harness.Records.ReadInvoiceAsync(1003, CancellationToken.None)).Should().BeNull();
    }

    /// <summary>An expired access token is refreshed first, and the rotated refresh token is kept.</summary>
    [Fact]
    public async Task ExpiredToken_IsRefreshedAndTheRotatedRefreshTokenKept()
    {
        await _harness.ConnectAsync(TimeSpan.FromMinutes(-1));
        _harness.Host.Documents.Add(TestDocuments.Invoice());
        _harness.Server.Enqueue(VendorReplies.Token);
        _harness.Server.Enqueue(VendorReplies.CustomerCreated);

        await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);

        var requests = _harness.Server.Requests;
        requests[0].PathAndQuery.Should().Be(PluginHarness.TokenPath);
        requests[0].Body.Should().Contain("grant_type=refresh_token").And.Contain("refresh_token=" + PluginHarness.SeededRefreshToken);
        requests[0].Authorization.Should().StartWith("Basic ");
        requests[1].Authorization.Should().Be("Bearer " + VendorReplies.RefreshedAccessToken);
        var kept = await _harness.Connections.ReadAsync(CancellationToken.None);
        kept!.Tokens.RefreshToken.Should().Be(VendorReplies.RotatedRefreshToken);
        (await _harness.PluginStore.GetAsync("connection", CancellationToken.None)).Should()
            .NotContain(VendorReplies.RotatedRefreshToken, "tokens are stored encrypted");
    }

    /// <summary>A 401 refreshes once and repeats the same write with the new token and the same request id.</summary>
    [Fact]
    public async Task RefusedToken_IsRefreshedAndTheWriteRepeated()
    {
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
        _harness.Host.Documents.Add(TestDocuments.Invoice());
        _harness.Server.Enqueue(new StubReply(HttpStatusCode.Unauthorized, VendorReplies.AuthenticationFault));
        _harness.Server.Enqueue(VendorReplies.Token);
        _harness.Server.Enqueue(VendorReplies.CustomerCreated);

        await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);

        var requests = _harness.Server.Requests;
        RequestIdOf(requests[0]).Should().Be(RequestIdOf(requests[2]));
        requests[2].Authorization.Should().Be("Bearer " + VendorReplies.RefreshedAccessToken);
    }

    /// <summary>A refused refresh token removes the connection and reports nothing as synced.</summary>
    [Fact]
    public async Task RefusedRefreshToken_DisconnectsAndKeepsTheInvoicePending()
    {
        await _harness.ConnectAsync(TimeSpan.FromMinutes(-1));
        _harness.Host.Documents.Add(TestDocuments.Invoice());
        _harness.Server.Enqueue(new StubReply(HttpStatusCode.BadRequest, VendorReplies.InvalidGrant));

        var reply = await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);

        reply.Body.Should().Be(new ClientSyncReport(null, 0, 1, 0));
        (await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None))!.LastError.Should().Be(SyncErrors.NotConnected);
        (await _harness.Connections.ReadAsync(CancellationToken.None)).Should().BeNull();
    }

    /// <summary>A refusal by QuickBooks fails the invoice with the vendor code, and never its free text.</summary>
    [Fact]
    public async Task VendorError_FailsTheInvoiceWithTheVendorCode()
    {
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
        _harness.Host.Documents.Add(TestDocuments.Invoice());
        _harness.Server.Enqueue(VendorReplies.CustomerCreated);
        _harness.Server.Enqueue(VendorReplies.EmptyQuery);
        _harness.Server.Enqueue(new StubReply(HttpStatusCode.BadRequest, VendorReplies.ValidationFault));

        var reply = await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);

        reply.Body.Should().Be(new ClientSyncReport(null, 0, 0, 1));
        var record = await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None);
        record!.State.Should().Be(SyncState.Failed);
        record.LastError.Should().Be("vendor_rejected:6000");
        record.QboInvoiceId.Should().BeNull();
    }

    /// <summary>When QuickBooks cannot be reached the invoice stays pending and nothing is reported as synced.</summary>
    [Fact]
    public async Task UnreachableVendor_KeepsTheInvoicePending()
    {
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
        _harness.Host.Documents.Add(TestDocuments.Invoice());
        _harness.Server.Enqueue(VendorReplies.CustomerCreated);
        _harness.Server.Enqueue(VendorReplies.EmptyQuery);
        _harness.Server.Enqueue(new StubReply(HttpStatusCode.OK, VendorReplies.InvoiceCreated, Delay: TimeSpan.FromSeconds(30)));

        var reply = await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);

        reply.Body.Should().Be(new ClientSyncReport(null, 0, 1, 0));
        var record = await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None);
        record!.State.Should().Be(SyncState.Pending);
        record.LastError.Should().Be(SyncErrors.VendorUnavailable);
        record.SyncedAt.Should().BeNull();
    }

    /// <summary>An invoice in a currency without a mapping is not sent, and needs a mapping.</summary>
    [Fact]
    public async Task UnmappedCurrency_SendsNothingAndNeedsAMapping()
    {
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
        _harness.Host.Documents.Add(TestDocuments.Invoice(currency: "EUR"));

        var reply = await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);

        reply.Body.Should().Be(new ClientSyncReport(null, 0, 0, 1));
        _harness.Server.Requests.Should().BeEmpty();
        var record = await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None);
        record!.State.Should().Be(SyncState.NeedsMapping);
        record.LastError.Should().Be(SyncErrors.CurrencyNotMapped);
    }

    /// <summary>A retry of an invoice that is not the client's is refused.</summary>
    [Fact]
    public async Task Retry_OfAnotherClientsInvoice_IsNotFound()
    {
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
        _harness.Host.Documents.Add(TestDocuments.Invoice(id: 999, clientId: 99));

        var reply = await _harness.ClientCallAsync(PluginRoutes.ClientRetry, PluginRouteMethod.Post, "{\"invoiceId\":\"999\"}");

        reply.Status.Should().Be(404);
        _harness.Server.Requests.Should().BeEmpty();
    }

    /// <summary>A host that does not offer the billing documents API is told so, instead of a silent empty sync.</summary>
    [Fact]
    public async Task HostWithoutBillingDocuments_IsRefusedClearly()
    {
        var reply = await _harness.AdminCallAsync(PluginRoutes.Backfill, PluginRouteMethod.Post, host: new PlainHost());

        reply.Status.Should().Be(501);
    }

    /// <summary>A host that refuses the plugin the billing documents answers 403 and nothing is sent.</summary>
    [Fact]
    public async Task HostThatDeniesBillingDocuments_AnswersForbidden()
    {
        _harness.Host.Deny = true;

        var reply = await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);

        reply.Status.Should().Be(403);
        _harness.Server.Requests.Should().BeEmpty();
    }

    /// <summary>Queues the answers of a first sync: the customer, the invoice number lookup, the invoice and one payment.</summary>
    private void EnqueueFirstSync()
    {
        _harness.Server.Enqueue(VendorReplies.CustomerCreated);
        _harness.Server.Enqueue(VendorReplies.EmptyQuery);
        _harness.Server.Enqueue(VendorReplies.InvoiceCreated);
        _harness.Server.Enqueue(VendorReplies.PaymentCreated);
    }

    /// <summary>Builds the invoice of the tests, paid in full by one payment.</summary>
    /// <returns>The invoice.</returns>
    private static BillingDocument PaidInvoice()
    {
        return TestDocuments.Invoice(
            BillingDocumentStatus.Settled,
            version: 2,
            payments: [TestDocuments.Payment(501, 120m, TestDocuments.IssuedAt.AddDays(1))]);
    }

    /// <summary>Reads the request id of a request.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The request id.</returns>
    private static string RequestIdOf(RecordedCall request)
    {
        return request.PathAndQuery.Split('?')[1].Split('&').Single(pair => pair.StartsWith("requestid=", StringComparison.Ordinal));
    }
}
