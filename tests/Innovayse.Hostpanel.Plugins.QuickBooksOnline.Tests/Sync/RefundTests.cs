using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Sync;

/// <summary>
/// Refunds: every refund is booked as a refund receipt with its own amount and its own date, a partial refund included, and a
/// refund is never booked twice.
/// </summary>
public sealed class RefundTests : IAsyncLifetime
{
    /// <summary>When the invoice was paid.</summary>
    private static readonly DateTimeOffset PaidAt = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    /// <summary>The plugin wired to the stub.</summary>
    private PluginHarness _harness = null!;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _harness = await PluginHarness.StartAsync();
        await _harness.MapUsdAsync();
        await _harness.MapVatAsync();
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
        _harness.Server.Enqueue(VendorReplies.CustomerCreated);
        _harness.Server.Enqueue(VendorReplies.EmptyQuery);
        _harness.Server.Enqueue(VendorReplies.InvoiceCreated);
        _harness.Server.Enqueue(VendorReplies.PaymentCreated);
        await _harness.SendAsync(TestDocuments.Event(
            BillingDocumentEventKind.InvoicePaid,
            TestDocuments.Invoice(BillingDocumentStatus.Settled, version: 2, payments: [Payment()]),
            payment: Payment()));
        _harness.Server.Requests.Should().HaveCount(4);
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        await _harness.DisposeAsync();
    }

    /// <summary>A partial refund is booked with its own amount and date, and is not left for the operator to book by hand.</summary>
    [Fact]
    public async Task PartialRefund_IsBookedWithItsOwnAmountAndDate()
    {
        var refund = TestDocuments.Refund(7001, 30m, new DateTimeOffset(2026, 3, 10, 14, 30, 0, TimeSpan.Zero));
        var document = TestDocuments.Invoice(BillingDocumentStatus.PartiallyRefunded, version: 3, payments: [Payment()], refunds: [refund]);
        _harness.Server.Enqueue(VendorReplies.RefundCreated);

        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.Refunded, document, refund: refund));

        var added = _harness.Server.Requests.Skip(4).ToList();
        added.Should().ContainSingle();
        added[0].PathAndQuery.Should().StartWith($"/v3/company/{PluginHarness.RealmId}/refundreceipt?requestid=hp");
        var body = TestDocuments.Body(added[0]);
        body["DocNumber"]!.GetValue<string>().Should().Be("HPR-7001");
        body["TxnDate"]!.GetValue<string>().Should().Be("2026-03-10", "the date of the refund, not the day the event was delivered");
        body["Line"]!.AsArray().Single()!["Amount"]!.GetValue<decimal>().Should().Be(30m);
        body["DepositToAccountRef"]!["value"]!.GetValue<string>().Should().Be("4");
        var record = await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None);
        record!.State.Should().Be(SyncState.Synced);
        record.LastError.Should().BeNull();
        record.Refunds[7001].Should().Be("66");
    }

    /// <summary>A second partial refund books only itself; the first is not booked again.</summary>
    [Fact]
    public async Task SecondPartialRefund_BooksOnlyTheNewRefund()
    {
        var first = TestDocuments.Refund(7001, 30m, new DateTimeOffset(2026, 3, 10, 14, 30, 0, TimeSpan.Zero));
        var second = TestDocuments.Refund(7002, 20m, new DateTimeOffset(2026, 3, 15, 9, 0, 0, TimeSpan.Zero));
        _harness.Server.Enqueue(VendorReplies.RefundCreated);
        await _harness.SendAsync(TestDocuments.Event(
            BillingDocumentEventKind.Refunded,
            TestDocuments.Invoice(BillingDocumentStatus.PartiallyRefunded, version: 3, payments: [Payment()], refunds: [first]),
            refund: first));
        var sent = _harness.Server.Requests.Count;
        _harness.Server.Enqueue(VendorReplies.RefundCreated);

        await _harness.SendAsync(TestDocuments.Event(
            BillingDocumentEventKind.Refunded,
            TestDocuments.Invoice(BillingDocumentStatus.PartiallyRefunded, version: 4, payments: [Payment()], refunds: [first, second]),
            refund: second));

        var added = _harness.Server.Requests.Skip(sent).ToList();
        added.Should().ContainSingle();
        var body = TestDocuments.Body(added[0]);
        body["DocNumber"]!.GetValue<string>().Should().Be("HPR-7002");
        body["TxnDate"]!.GetValue<string>().Should().Be("2026-03-15");
        body["Line"]!.AsArray().Single()!["Amount"]!.GetValue<decimal>().Should().Be(20m);
    }

    /// <summary>A refund of the whole invoice is one refund receipt for the whole amount, on its own date.</summary>
    [Fact]
    public async Task FullRefund_IsBookedForTheWholeAmount()
    {
        var refund = TestDocuments.Refund(7003, 120m, new DateTimeOffset(2026, 3, 12, 8, 0, 0, TimeSpan.Zero));
        _harness.Server.Enqueue(VendorReplies.RefundCreated);

        await _harness.SendAsync(TestDocuments.Event(
            BillingDocumentEventKind.Refunded,
            TestDocuments.Invoice(BillingDocumentStatus.Refunded, version: 3, payments: [Payment()], refunds: [refund]),
            refund: refund));

        var body = TestDocuments.Body(_harness.Server.Requests[^1]);
        body["TxnDate"]!.GetValue<string>().Should().Be("2026-03-12");
        body["Line"]!.AsArray().Single()!["Amount"]!.GetValue<decimal>().Should().Be(120m);
    }

    /// <summary>The same refund event delivered again writes nothing.</summary>
    [Fact]
    public async Task RedeliveredRefundEvent_WritesNothingTwice()
    {
        var refund = TestDocuments.Refund(7001, 30m, new DateTimeOffset(2026, 3, 10, 14, 30, 0, TimeSpan.Zero));
        var refunded = TestDocuments.Event(
            BillingDocumentEventKind.Refunded,
            TestDocuments.Invoice(BillingDocumentStatus.PartiallyRefunded, version: 3, payments: [Payment()], refunds: [refund]),
            refund: refund);
        _harness.Server.Enqueue(VendorReplies.RefundCreated);
        await _harness.SendAsync(refunded);
        var sent = _harness.Server.Requests.Count;

        await _harness.SendAsync(refunded);

        _harness.Server.Requests.Should().HaveCount(sent);
    }

    /// <summary>Builds the payment of the tests: the whole invoice, paid on <see cref="PaidAt"/>.</summary>
    /// <returns>The payment.</returns>
    private static BillingPayment Payment()
    {
        return TestDocuments.Payment(501, 120m, PaidAt);
    }
}
