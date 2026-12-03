using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Endpoints;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Mapping;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Sync;

/// <summary>
/// The tax of every line: each panel tax (name, rate, jurisdiction) is booked with the QuickBooks tax code the operator
/// mapped it to; a tax without a mapping stops the invoice, and the plugin never guesses a code.
/// </summary>
public sealed class TaxMappingSyncTests : IAsyncLifetime
{
    /// <summary>The plugin wired to the stub.</summary>
    private PluginHarness _harness = null!;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _harness = await PluginHarness.StartAsync();
        await _harness.MapUsdAsync();
        await _harness.ConnectAsync(TimeSpan.FromHours(1));
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        await _harness.DisposeAsync();
    }

    /// <summary>Lines with different taxes get the different codes their taxes are mapped to.</summary>
    [Fact]
    public async Task EachLineGetsTheCodeOfItsOwnTax()
    {
        await MapAsync("VAT", 20m, "DE", "5");
        await MapAsync("Sales tax", 7.25m, "US-CA", "9");
        var document = TestDocuments.Invoice(
            lines:
            [
                TestDocuments.HostingLine(),
                TestDocuments.Line(2, "Licence", 1m, 40m, 0m, 40m, new BillingTaxLine("sales tax", 7.25m, "us-ca", 40m, 2.9m, false)),
            ]);
        EnqueueNewInvoice();

        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.InvoiceIssued, document));

        var lines = TestDocuments.Body(_harness.Server.Requests[2])["Line"]!.AsArray();
        lines[0]!["SalesItemLineDetail"]!["TaxCodeRef"]!["value"]!.GetValue<string>().Should().Be("5");
        lines[1]!["SalesItemLineDetail"]!["TaxCodeRef"]!["value"]!.GetValue<string>().Should().Be("9");
    }

    /// <summary>A line without tax takes the currency's untaxed code, when the operator set one.</summary>
    [Fact]
    public async Task UntaxedLine_TakesTheCurrencysUntaxedCode()
    {
        await new MappingStore(_harness.PluginStore).SetAsync(
            new CurrencyMapping { Currency = "USD", IncomeItemId = "1", DepositAccountId = "4", UntaxedTaxCodeId = "NON" },
            CancellationToken.None);
        EnqueueNewInvoice();

        await _harness.SendAsync(TestDocuments.Event(
            BillingDocumentEventKind.InvoiceIssued, TestDocuments.Invoice(lines: [TestDocuments.Line(1, "Setup", 1m, 5m, 0m, 5m)])));

        TestDocuments.Body(_harness.Server.Requests[2])["Line"]!.AsArray().Single()!["SalesItemLineDetail"]!["TaxCodeRef"]!["value"]!
            .GetValue<string>().Should().Be("NON");
    }

    /// <summary>A tax without a mapping stops the invoice as needing a mapping, with a clear reason, and sends nothing.</summary>
    [Fact]
    public async Task MissingTaxMapping_NeedsMappingAndSendsNothing()
    {
        var document = TestDocuments.Invoice(
            lines: [TestDocuments.Line(1, "Hosting", 1m, 100m, 0m, 100m, new BillingTaxLine("GST", 10m, "AU", 100m, 10m, false))]);

        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.InvoiceIssued, document));

        _harness.Server.Requests.Should().BeEmpty("no customer and no invoice is written on a guessed code");
        var record = await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None);
        record!.State.Should().Be(SyncState.NeedsMapping);
        record.LastError.Should().Be("tax_not_mapped:GST:10:AU");
    }

    /// <summary>A mapping with another rate or place is not the mapping of the tax: the tax stays unmapped.</summary>
    [Theory]
    [InlineData("VAT", 19, "DE")]
    [InlineData("VAT", 20, "FR")]
    [InlineData("VAT", 20, null)]
    [InlineData("Levy", 20, "DE")]
    public async Task MappingOfAnotherRateOrPlace_DoesNotApply(string name, int rate, string? jurisdiction)
    {
        await MapAsync(name, rate, jurisdiction, "5");
        var document = TestDocuments.Invoice(); // VAT, 20 %, DE

        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.InvoiceIssued, document));

        var record = await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None);
        record!.State.Should().Be(SyncState.NeedsMapping);
        record.LastError.Should().Be("tax_not_mapped:VAT:20:DE");
    }

    /// <summary>A reverse-charged line carries a tax of rate zero that needs its own mapping.</summary>
    [Fact]
    public async Task ReverseChargeTax_NeedsItsOwnMapping()
    {
        await MapAsync("VAT", 20m, "DE", "5");
        var document = TestDocuments.Invoice(
            lines: [TestDocuments.Line(1, "Hosting", 1m, 100m, 0m, 100m, new BillingTaxLine("VAT", 0m, "DE", 100m, 0m, ReverseCharge: true))]);

        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.InvoiceIssued, document));

        (await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None))!.LastError.Should().Be("tax_not_mapped:VAT:0:DE");

        await MapAsync("VAT", 0m, "DE", "7");
        EnqueueNewInvoice();
        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.InvoiceUpdated, document with { Version = 2 }));

        TestDocuments.Body(_harness.Server.Requests[2])["Line"]!.AsArray().Single()!["SalesItemLineDetail"]!["TaxCodeRef"]!["value"]!
            .GetValue<string>().Should().Be("7");
    }

    /// <summary>Two taxes on one line need one QuickBooks code: mapped to different codes the line cannot be booked.</summary>
    [Fact]
    public async Task TwoTaxesMappedToDifferentCodes_NeedAMapping()
    {
        await MapAsync("State tax", 6m, "US-CA", "11");
        await MapAsync("City tax", 1m, "US-CA", "12");
        var document = TestDocuments.Invoice(
            lines:
            [
                TestDocuments.Line(
                    1,
                    "Hosting",
                    1m,
                    100m,
                    0m,
                    100m,
                    new BillingTaxLine("State tax", 6m, "US-CA", 100m, 6m, false),
                    new BillingTaxLine("City tax", 1m, "US-CA", 100m, 1m, false)),
            ]);

        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.InvoiceIssued, document));

        var record = await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None);
        record!.State.Should().Be(SyncState.NeedsMapping);
        record.LastError.Should().Be(SyncErrors.TaxCodesDiffer);
        _harness.Server.Requests.Should().BeEmpty();
    }

    /// <summary>Two taxes on one line mapped to the same (composite) QuickBooks code book with that code.</summary>
    [Fact]
    public async Task TwoTaxesMappedToOneCode_UseThatCode()
    {
        await MapAsync("State tax", 6m, "US-CA", "11");
        await MapAsync("City tax", 1m, "US-CA", "11");
        var document = TestDocuments.Invoice(
            lines:
            [
                TestDocuments.Line(
                    1,
                    "Hosting",
                    1m,
                    100m,
                    0m,
                    100m,
                    new BillingTaxLine("State tax", 6m, "US-CA", 100m, 6m, false),
                    new BillingTaxLine("City tax", 1m, "US-CA", 100m, 1m, false)),
            ]);
        EnqueueNewInvoice();

        await _harness.SendAsync(TestDocuments.Event(BillingDocumentEventKind.InvoiceIssued, document));

        TestDocuments.Body(_harness.Server.Requests[2])["Line"]!.AsArray().Single()!["SalesItemLineDetail"]!["TaxCodeRef"]!["value"]!
            .GetValue<string>().Should().Be("11");
    }

    /// <summary>Once the operator sets the missing mapping, the retry of the invoice goes through.</summary>
    [Fact]
    public async Task AfterTheMappingIsSet_TheRetrySyncsTheInvoice()
    {
        _harness.Host.Documents.Add(TestDocuments.Invoice());
        await _harness.ClientCallAsync(PluginRoutes.ClientSync, PluginRouteMethod.Post);
        (await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None))!.State.Should().Be(SyncState.NeedsMapping);
        var save = await _harness.AdminCallAsync(
            PluginRoutes.TaxMappings, PluginRouteMethod.Post, """{"name":"VAT","rate":20,"jurisdiction":"de","taxCodeId":"5"}""");
        save.Status.Should().Be(200);
        EnqueueNewInvoice();

        var reply = await _harness.ClientCallAsync(PluginRoutes.ClientRetry, PluginRouteMethod.Post, "{\"invoiceId\":\"1001\"}");

        reply.Body.Should().Be(new ClientSyncReport(null, 1, 0, 0));
        (await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None))!.State.Should().Be(SyncState.Synced);
    }

    /// <summary>The tax mapping routes set, list and remove a mapping, and refuse values that are not a tax.</summary>
    [Fact]
    public async Task TaxMappingRoutes_SetListRemoveAndValidate()
    {
        (await _harness.AdminCallAsync(PluginRoutes.TaxMappings, PluginRouteMethod.Post, """{"name":"VAT","rate":"20","jurisdiction":"DE","taxCodeId":"5"}""")).Status
            .Should().Be(200);
        (await _harness.AdminCallAsync(PluginRoutes.TaxMappings, PluginRouteMethod.Post, """{"name":"VAT","rate":20,"jurisdiction":"DE","taxCodeId":"6"}""")).Status
            .Should().Be(200, "the same tax is replaced");
        (await new TaxMappingStore(_harness.PluginStore).ListAsync(CancellationToken.None)).Should().ContainSingle().Which.TaxCodeId.Should().Be("6");

        foreach (var invalid in new[]
        {
            """{"name":"","rate":20,"taxCodeId":"5"}""",
            """{"name":"VAT","rate":-1,"taxCodeId":"5"}""",
            """{"name":"VAT","rate":101,"taxCodeId":"5"}""",
            """{"name":"VAT","rate":20,"jurisdiction":"Germany","taxCodeId":"5"}""",
            """{"name":"VAT","rate":20,"taxCodeId":"5; drop"}""",
            """{"name":"VAT","rate":20}""",
        })
        {
            (await _harness.AdminCallAsync(PluginRoutes.TaxMappings, PluginRouteMethod.Post, invalid)).Status.Should().Be(400, invalid);
        }

        (await _harness.AdminCallAsync(PluginRoutes.TaxMappingsRemove, PluginRouteMethod.Post, """{"name":"vat","rate":20,"jurisdiction":"de"}""")).Status
            .Should().Be(204);
        (await _harness.AdminCallAsync(PluginRoutes.TaxMappingsRemove, PluginRouteMethod.Post, """{"name":"VAT","rate":20,"jurisdiction":"DE"}""")).Status
            .Should().Be(404);
    }

    /// <summary>Sets a tax mapping.</summary>
    /// <param name="name">The tax name.</param>
    /// <param name="rate">The rate in percent.</param>
    /// <param name="jurisdiction">The jurisdiction, or <see langword="null"/>.</param>
    /// <param name="code">The QuickBooks tax code id.</param>
    /// <returns>A task that completes when it is saved.</returns>
    private Task MapAsync(string name, decimal rate, string? jurisdiction, string code)
    {
        return new TaxMappingStore(_harness.PluginStore).SetAsync(
            new TaxMapping { Name = name, Rate = rate, Jurisdiction = jurisdiction, TaxCodeId = code }, CancellationToken.None);
    }

    /// <summary>Queues the answers of a new customer and a new invoice.</summary>
    private void EnqueueNewInvoice()
    {
        _harness.Server.Enqueue(VendorReplies.CustomerCreated);
        _harness.Server.Enqueue(VendorReplies.EmptyQuery);
        _harness.Server.Enqueue(VendorReplies.InvoiceCreated);
    }
}
