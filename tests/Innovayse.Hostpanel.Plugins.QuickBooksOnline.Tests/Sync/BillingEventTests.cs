using System.Net;
using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Sync;

/// <summary>
/// The events the host's outbox delivers to <see cref="QuickBooksOnlinePlugin.OnBillingDocumentEventAsync"/>: which write each
/// kind leads to, that a repeated or late event writes nothing, that a stale version is skipped, and that a wait for
/// QuickBooks is told to the host so it delivers the event again.
/// </summary>
public sealed class BillingEventTests : IAsyncLifetime
{
    /// <summary>The plugin wired to the stub.</summary>
    private PluginHarness _harness = null!;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _harness = await PluginHarness.StartAsync();
        await _harness.MapUsdAsync();
        await _harness.MapVatAsync();
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        await _harness.DisposeAsync();
    }

    /// <summary>An issued invoice writes the customer from the billing party and one QuickBooks line per panel line.</summary>
    [Fact]
    public async Task InvoiceIssued_WritesTheCustomerAndEveryLine()
    {
        var document = TestDocuments.Invoice(
            lines:
            [
                TestDocuments.HostingLine(),
                TestDocuments.Line(2, "Domain example.com", 2m, 10m, 10m, 18m, new BillingTaxLine("VAT", 20m, "DE", 18m, 3.6m, false)),
                TestDocuments.Line(3, "Setup", 1m, 5m, 0m, 5m),
            ]);
        EnqueueNewInvoice();

        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.InvoiceIssued, document));

        var requests = _harness.Server.Requests;
        requests.Select(request => request.PathAndQuery.Split('?')[0]).Should().Equal(
            $"/v3/company/{PluginHarness.RealmId}/customer",
            $"/v3/company/{PluginHarness.RealmId}/query",
            $"/v3/company/{PluginHarness.RealmId}/invoice");
        var customer = TestDocuments.Body(requests[0]);
        customer["DisplayName"]!.GetValue<string>().Should().Be("Acme Ltd (HP-7)");
        customer["PrimaryEmailAddr"]!["Address"]!.GetValue<string>().Should().Be("billing@acme.example");
        customer["BillAddr"]!["City"]!.GetValue<string>().Should().Be("Berlin");
        customer["BillAddr"]!["Country"]!.GetValue<string>().Should().Be("DE");
        customer.ToJsonString().Should().NotContain("TaxId", "only what an invoice needs is sent");

        var invoice = TestDocuments.Body(requests[2]);
        invoice["CustomerRef"]!["value"]!.GetValue<string>().Should().Be(VendorReplies.CustomerId);
        invoice["TxnDate"]!.GetValue<string>().Should().Be("2026-03-01");
        invoice["DueDate"]!.GetValue<string>().Should().Be("2026-03-31");
        var lines = invoice["Line"]!.AsArray();
        lines.Should().HaveCount(3);
        var second = lines[1]!["SalesItemLineDetail"]!;
        lines[1]!["Amount"]!.GetValue<decimal>().Should().Be(18m);
        second["Qty"]!.GetValue<decimal>().Should().Be(2m);
        second["UnitPrice"]!.GetValue<decimal>().Should().Be(10m);
        second["DiscountRate"]!.GetValue<decimal>().Should().Be(10m);
        second["TaxCodeRef"]!["value"]!.GetValue<string>().Should().Be("5");
        lines[2]!["SalesItemLineDetail"]!["TaxCodeRef"].Should().BeNull("an untaxed line carries no code when none is mapped for it");
        (await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None))!.State.Should().Be(SyncState.Synced);
    }

    /// <summary>Every payment is booked with its own amount and date, and only once.</summary>
    [Fact]
    public async Task PaymentRecorded_BooksOnlyTheNewPaymentWithItsOwnAmountAndDate()
    {
        await IssueAsync();
        var first = TestDocuments.Payment(501, 50m, new DateTimeOffset(2026, 3, 3, 8, 0, 0, TimeSpan.Zero));
        var afterFirst = TestDocuments.Invoice(version: 2, payments: [first]);
        _harness.Server.Enqueue(VendorReplies.PaymentCreated);

        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.PaymentRecorded, afterFirst, payment: first));

        var requests = _harness.Server.Requests;
        var payment = TestDocuments.Body(requests[^1]);
        requests.Should().HaveCount(4);
        requests[^1].PathAndQuery.Should().Contain("/payment?requestid=hp");
        payment["TotalAmt"]!.GetValue<decimal>().Should().Be(50m);
        payment["TxnDate"]!.GetValue<string>().Should().Be("2026-03-03");

        var second = TestDocuments.Payment(502, 70m, new DateTimeOffset(2026, 3, 9, 8, 0, 0, TimeSpan.Zero));
        var afterSecond = TestDocuments.Invoice(BillingDocumentStatus.Settled, version: 3, payments: [first, second]);
        _harness.Server.Enqueue(VendorReplies.PaymentCreated);

        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.InvoicePaid, afterSecond, payment: second));

        var added = _harness.Server.Requests.Skip(4).ToList();
        added.Should().ContainSingle();
        TestDocuments.Body(added[0])["TotalAmt"]!.GetValue<decimal>().Should().Be(70m);
        TestDocuments.Body(added[0])["TxnDate"]!.GetValue<string>().Should().Be("2026-03-09");
        (await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None))!.Payments.Keys.Should().BeEquivalentTo([501, 502]);
    }

    /// <summary>A cancelled invoice is voided in QuickBooks.</summary>
    [Fact]
    public async Task InvoiceVoided_VoidsTheQuickBooksInvoice()
    {
        await IssueAsync();
        _harness.Server.Enqueue(VendorReplies.InvoiceCreated);
        var voided = TestDocuments.Invoice(BillingDocumentStatus.Voided, version: 2);

        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.InvoiceVoided, voided));

        var requests = _harness.Server.Requests;
        requests.Should().HaveCount(5);
        requests[^1].PathAndQuery.Should().Contain("operation=void");
        var record = await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None);
        record!.Voided.Should().BeTrue();
        record.State.Should().Be(SyncState.Synced);
    }

    /// <summary>A credit note is not booked, and writes nothing.</summary>
    [Fact]
    public async Task CreditNoteEvent_WritesNothing()
    {
        var creditNote = TestDocuments.Invoice() with { Kind = BillingDocumentKind.CreditNote, RelatedInvoiceId = TestDocuments.InvoiceId };

        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.CreditNoteIssued, creditNote));

        _harness.Server.Requests.Should().BeEmpty();
        (await _harness.Records.ReadInvoiceAsync(creditNote.DocumentId, CancellationToken.None)).Should().BeNull();
    }

    /// <summary>The document carries the whole state, so an event kind this plugin does not know still syncs the invoice.</summary>
    [Fact]
    public async Task UnknownEventKind_StillSyncsTheDocument()
    {
        EnqueueNewInvoice();

        await _harness.SendAsync(TestDocuments.Event((BillingDocumentEventKind)99, TestDocuments.Invoice()));

        _harness.Server.Requests.Should().HaveCount(3);
    }

    /// <summary>The host delivers at least once: the same event again writes nothing.</summary>
    [Fact]
    public async Task RedeliveredEvent_WritesNothingTwice()
    {
        var issued = TestDocuments.Event(BillingDocumentEventKind.InvoiceIssued, TestDocuments.Invoice());
        EnqueueNewInvoice();
        await _harness.SendAsync(issued);
        var sent = _harness.Server.Requests.Count;

        await _harness.SendAsync(issued);

        _harness.Server.Requests.Should().HaveCount(sent);
    }

    /// <summary>An event with a lower version than the one already taken in never overwrites the newer state.</summary>
    [Fact]
    public async Task StaleVersion_IsSkipped()
    {
        var newer = TestDocuments.Invoice(version: 7);
        EnqueueNewInvoice();
        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.InvoiceUpdated, newer));
        var sent = _harness.Server.Requests.Count;
        var older = TestDocuments.Invoice(version: 6, lines: [TestDocuments.Line(1, "Old line", 1m, 1m, 0m, 1m, TestDocuments.Vat)]);

        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.InvoiceIssued, older));

        _harness.Server.Requests.Should().HaveCount(sent);
        var record = await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None);
        record!.Version.Should().Be(7);
        record.Total.Should().Be(120m);
    }

    /// <summary>A newer version that changes the lines rewrites the invoice before any payment is booked.</summary>
    [Fact]
    public async Task NewerVersion_RewritesTheInvoiceLines()
    {
        await IssueAsync();
        var changed = TestDocuments.Invoice(
            version: 2, lines: [TestDocuments.Line(1, "Web hosting, two years", 2m, 100m, 0m, 200m, new BillingTaxLine("VAT", 20m, "DE", 200m, 40m, false))]);
        _harness.Server.Enqueue(VendorReplies.InvoiceCreated);
        _harness.Server.Enqueue(VendorReplies.InvoiceCreated);

        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.InvoiceUpdated, changed));

        var update = _harness.Server.Requests[^1];
        update.PathAndQuery.Should().Contain("/invoice?requestid=hp");
        var body = TestDocuments.Body(update);
        body["sparse"]!.GetValue<bool>().Should().BeTrue();
        body["Line"]!.AsArray().Single()!["Amount"]!.GetValue<decimal>().Should().Be(200m);
    }

    /// <summary>A payment reversal cannot be booked automatically: the rest is booked and the invoice needs review.</summary>
    [Fact]
    public async Task PaymentReversal_NeedsReview()
    {
        await IssueAsync();
        var payment = TestDocuments.Payment(501, 120m, TestDocuments.IssuedAt.AddDays(1));
        var reversal = TestDocuments.Payment(502, 120m, TestDocuments.IssuedAt.AddDays(2), isReversal: true);
        _harness.Server.Enqueue(VendorReplies.PaymentCreated);

        await _harness.SendAsync(TestDocuments.Event(
            BillingDocumentEventKind.PaymentReversed, TestDocuments.Invoice(version: 3, payments: [payment, reversal]), payment: reversal));

        var record = await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None);
        record!.State.Should().Be(SyncState.NeedsReview);
        record.LastError.Should().Be(SyncErrors.PaymentReversalNotBooked);
        record.Payments.Keys.Should().BeEquivalentTo([501]);
    }

    /// <summary>When QuickBooks cannot be reached the plugin asks the host to deliver again, and the delivery repeats the same request id.</summary>
    [Fact]
    public async Task UnreachableVendor_AsksTheHostToDeliverAgain_AndTheRetryReusesTheRequestId()
    {
        var issued = TestDocuments.Event(BillingDocumentEventKind.InvoiceIssued, TestDocuments.Invoice());
        _harness.Server.Enqueue(VendorReplies.CustomerCreated);
        _harness.Server.Enqueue(VendorReplies.EmptyQuery);
        _harness.Server.Enqueue(new StubReply(HttpStatusCode.ServiceUnavailable, string.Empty));

        var first = () => _harness.SendAsync(issued);

        (await first.Should().ThrowAsync<SyncDeferredException>()).Which.Code.Should().Be(SyncErrors.VendorUnavailable);
        _harness.Server.Enqueue(VendorReplies.EmptyQuery);
        _harness.Server.Enqueue(VendorReplies.InvoiceCreated);
        await _harness.SendAsync(issued);
        var creates = _harness.Server.Requests.Where(request => request.PathAndQuery.Contains("/invoice?")).ToList();
        creates.Should().HaveCount(2);
        RequestIdOf(creates[0]).Should().Be(RequestIdOf(creates[1]));
        (await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None))!.State.Should().Be(SyncState.Synced);
    }

    /// <summary>A plugin that is not connected asks the host to deliver again instead of dropping the event.</summary>
    [Fact]
    public async Task NotConnected_AsksTheHostToDeliverAgain()
    {
        await _harness.Connections.RemoveAsync(CancellationToken.None);

        var send = () => _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.InvoiceIssued, TestDocuments.Invoice()));

        (await send.Should().ThrowAsync<SyncDeferredException>()).Which.Code.Should().Be(SyncErrors.NotConnected);
        _harness.Server.Requests.Should().BeEmpty();
    }

    /// <summary>A refusal by QuickBooks is recorded for the operator and does not block the host's outbox for the document.</summary>
    [Fact]
    public async Task VendorRefusal_IsRecordedAndTheEventIsDone()
    {
        _harness.Server.Enqueue(VendorReplies.CustomerCreated);
        _harness.Server.Enqueue(VendorReplies.EmptyQuery);
        _harness.Server.Enqueue(new StubReply(HttpStatusCode.BadRequest, VendorReplies.ValidationFault));

        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.InvoiceIssued, TestDocuments.Invoice()));

        var record = await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None);
        record!.State.Should().Be(SyncState.Failed);
        record.LastError.Should().Be("vendor_rejected:6000");
    }

    /// <summary>Syncs a new invoice so a later event has a QuickBooks invoice to work on.</summary>
    /// <returns>A task that completes when it is written.</returns>
    private async Task IssueAsync()
    {
        EnqueueNewInvoice();
        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.InvoiceIssued, TestDocuments.Invoice()));
        _harness.Server.Requests.Should().HaveCount(3);
    }

    /// <summary>Queues the answers of a new customer and a new invoice.</summary>
    private void EnqueueNewInvoice()
    {
        _harness.Server.Enqueue(VendorReplies.CustomerCreated);
        _harness.Server.Enqueue(VendorReplies.EmptyQuery);
        _harness.Server.Enqueue(VendorReplies.InvoiceCreated);
    }

    /// <summary>Reads the request id of a request.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The request id.</returns>
    private static string RequestIdOf(RecordedCall request)
    {
        return request.PathAndQuery.Split('?')[1].Split('&').Single(pair => pair.StartsWith("requestid=", StringComparison.Ordinal));
    }
}
