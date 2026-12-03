using System.Globalization;
using System.Text.Json.Nodes;
using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;

/// <summary>Builds the panel billing documents and events the tests use. The test data is made up; it is no real client's.</summary>
internal static class TestDocuments
{
    /// <summary>The panel invoice the tests sync.</summary>
    public const int InvoiceId = 1001;

    /// <summary>The panel client the tests sync.</summary>
    public const int ClientId = PluginHarness.ClientId;

    /// <summary>The moment the test invoices were issued.</summary>
    public static readonly DateTimeOffset IssuedAt = new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The 20 percent VAT of Germany on a net amount of 100.</summary>
    public static BillingTaxLine Vat { get; } = new("VAT", 20m, "DE", 100m, 20m, false);

    /// <summary>Builds the billing party of a client.</summary>
    /// <param name="clientId">The client id.</param>
    /// <returns>The party.</returns>
    public static BillingParty Client(int clientId = ClientId)
    {
        return new BillingParty(
            clientId,
            "ref-" + clientId.ToString(CultureInfo.InvariantCulture),
            "Acme Ltd",
            null,
            "billing@acme.example",
            null,
            new BillingAddress("1 Main Street", null, "Berlin", null, "10115", "DE"));
    }

    /// <summary>Builds one document line.</summary>
    /// <param name="lineId">The line id.</param>
    /// <param name="description">The description.</param>
    /// <param name="quantity">The quantity.</param>
    /// <param name="unitPrice">The price of one unit.</param>
    /// <param name="discountPercent">The discount in percent.</param>
    /// <param name="net">The line amount after discount.</param>
    /// <param name="taxes">The taxes of the line.</param>
    /// <returns>The line.</returns>
    public static BillingDocumentLine Line(
        int lineId, string description, decimal quantity, decimal unitPrice, decimal discountPercent, decimal net, params BillingTaxLine[] taxes)
    {
        return new BillingDocumentLine(
            lineId, description, quantity, unitPrice, discountPercent, net, taxes.Sum(tax => tax.Amount), taxes, null, "service");
    }

    /// <summary>Builds the one hosting line of the default invoice: 100 net with 20 percent VAT.</summary>
    /// <returns>The line.</returns>
    public static BillingDocumentLine HostingLine()
    {
        return Line(1, "Web hosting", 1m, 100m, 0m, 100m, Vat);
    }

    /// <summary>Builds an issued invoice; totals follow from the lines, payments and refunds.</summary>
    /// <param name="status">The accounting status.</param>
    /// <param name="version">The version of the document.</param>
    /// <param name="lines">The lines; the one hosting line when <see langword="null"/>.</param>
    /// <param name="payments">The payments and reversals.</param>
    /// <param name="refunds">The refunds.</param>
    /// <param name="id">The invoice id.</param>
    /// <param name="clientId">The client id.</param>
    /// <param name="currency">The currency.</param>
    /// <returns>The invoice.</returns>
    public static BillingDocument Invoice(
        BillingDocumentStatus status = BillingDocumentStatus.Open,
        long version = 1,
        IReadOnlyList<BillingDocumentLine>? lines = null,
        IReadOnlyList<BillingPayment>? payments = null,
        IReadOnlyList<BillingRefund>? refunds = null,
        int id = InvoiceId,
        int clientId = ClientId,
        string currency = "USD")
    {
        IReadOnlyList<BillingDocumentLine> all = lines ?? [HostingLine()];
        IReadOnlyList<BillingPayment> paid = payments ?? [];
        IReadOnlyList<BillingRefund> refunded = refunds ?? [];
        var subTotal = all.Sum(line => line.NetAmount);
        var taxTotal = all.Sum(line => line.TaxAmount);
        return new BillingDocument(
            BillingDocumentKind.Invoice,
            id,
            "INV-" + id.ToString(CultureInfo.InvariantCulture),
            status,
            currency,
            IssuedAt,
            IssuedAt.AddDays(30),
            paid.Any(payment => !payment.IsReversal) ? paid.Where(payment => !payment.IsReversal).Max(payment => payment.ReceivedAt) : null,
            TaxInclusive: false,
            subTotal,
            taxTotal,
            CreditApplied: 0m,
            subTotal + taxTotal,
            paid.Where(payment => !payment.IsReversal).Sum(payment => payment.Amount) - paid.Where(payment => payment.IsReversal).Sum(payment => payment.Amount),
            refunded.Sum(refund => refund.Amount),
            all,
            Client(clientId),
            null,
            paid,
            refunded,
            version);
    }

    /// <summary>Builds a payment.</summary>
    /// <param name="paymentId">The payment id.</param>
    /// <param name="amount">The amount.</param>
    /// <param name="receivedAt">When it was received.</param>
    /// <param name="isReversal">Whether it takes back an earlier payment.</param>
    /// <returns>The payment.</returns>
    public static BillingPayment Payment(int paymentId, decimal amount, DateTimeOffset receivedAt, bool isReversal = false)
    {
        return new BillingPayment(paymentId, amount, "USD", receivedAt, "manual", 0m, null, isReversal);
    }

    /// <summary>Builds a refund.</summary>
    /// <param name="refundId">The refund id.</param>
    /// <param name="amount">What this refund returned.</param>
    /// <param name="refundedAt">When it was recorded.</param>
    /// <returns>The refund.</returns>
    public static BillingRefund Refund(int refundId, decimal amount, DateTimeOffset refundedAt)
    {
        return new BillingRefund(refundId, amount, "USD", refundedAt, "manual", null, null);
    }

    /// <summary>Builds the event the host delivers for a change of a document.</summary>
    /// <param name="kind">What happened.</param>
    /// <param name="document">The document right after the change.</param>
    /// <param name="payment">The payment of a payment event.</param>
    /// <param name="refund">The refund of a refund event.</param>
    /// <returns>The event; its key is built from ids only, as the host's is.</returns>
    public static BillingDocumentEvent Event(
        BillingDocumentEventKind kind, BillingDocument document, BillingPayment? payment = null, BillingRefund? refund = null)
    {
        return new BillingDocumentEvent(
            string.Create(CultureInfo.InvariantCulture, $"{(int)kind}:{document.DocumentId}:{document.Version}"),
            kind,
            document.IssuedAt,
            document,
            payment,
            refund);
    }

    /// <summary>Reads the JSON body of a recorded request.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The body.</returns>
    public static JsonObject Body(RecordedCall request)
    {
        return (JsonObject)JsonNode.Parse(request.Body)!;
    }
}
