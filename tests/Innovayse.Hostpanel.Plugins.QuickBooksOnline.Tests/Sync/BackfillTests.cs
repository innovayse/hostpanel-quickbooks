using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Endpoints;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Sync;

/// <summary>
/// The backfill: it reads the host's invoices page by page, keeps a checkpoint (the cursor of the page it is on and, after a
/// complete run, the moment from which the next run reads), resumes where an outage stopped it, and never lets a page that
/// is older than what events brought in overwrite a newer state.
/// </summary>
public sealed class BackfillTests : IAsyncLifetime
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

    /// <summary>The backfill reads every page, following the cursor, and keeps the moment from which the next run reads.</summary>
    [Fact]
    public async Task Run_PagesThroughEveryInvoiceAndKeepsTheCheckpoint()
    {
        AddVoided(1, 5);
        _harness.Host.PageLimit = 2;

        var reply = await _harness.AdminCallAsync(PluginRoutes.Backfill, PluginRouteMethod.Post);

        reply.Body.Should().Be(new BackfillReport(5, 5, 0, 0, Complete: true, Error: null));
        var queries = _harness.Host.Queries;
        queries.Select(query => query.Cursor).Should().Equal(null, "2", "4");
        queries.Should().OnlyContain(query => query.Kind == BillingDocumentKind.Invoice && query.ChangedSince == null);
        var checkpoint = await new BackfillStore(_harness.PluginStore).ReadAsync(CancellationToken.None);
        checkpoint.RunStartedAt.Should().BeNull("the run is complete");
        checkpoint.CompletedUpTo.Should().Be(_harness.Clock.GetUtcNow() - TimeSpan.FromMinutes(5));
    }

    /// <summary>The next run reads only what changed since the last complete one.</summary>
    [Fact]
    public async Task NextRun_ReadsOnlyWhatChangedSinceTheLastCompleteRun()
    {
        AddVoided(1, 3);
        await _harness.AdminCallAsync(PluginRoutes.Backfill, PluginRouteMethod.Post);
        var watermark = _harness.Clock.GetUtcNow() - TimeSpan.FromMinutes(5);
        _harness.Clock.Advance(TimeSpan.FromHours(1));
        _harness.Host.ChangedAt[2] = _harness.Clock.GetUtcNow();
        _harness.Host.ChangedAt[3] = watermark.AddMinutes(-1);
        _harness.Host.Queries.Clear();

        var reply = await _harness.AdminCallAsync(PluginRoutes.Backfill, PluginRouteMethod.Post);

        _harness.Host.Queries.Should().ContainSingle().Which.ChangedSince.Should().Be(watermark);
        reply.Body.Should().Be(new BackfillReport(1, 1, 0, 0, Complete: true, Error: null));
    }

    /// <summary>A run that cannot reach QuickBooks stops on its page; the next request resumes from the saved cursor, not from the start.</summary>
    [Fact]
    public async Task Run_StopsWhenQuickBooksIsUnreachable_AndResumesFromTheSavedCursor()
    {
        _harness.Host.Documents.Add(TestDocuments.Invoice(BillingDocumentStatus.Voided, id: 1));
        _harness.Host.Documents.Add(TestDocuments.Invoice(BillingDocumentStatus.Voided, id: 2));
        _harness.Host.Documents.Add(TestDocuments.Invoice(id: 3));
        _harness.Host.Documents.Add(TestDocuments.Invoice(id: 4));
        _harness.Host.PageLimit = 2;

        var stopped = await _harness.AdminCallAsync(PluginRoutes.Backfill, PluginRouteMethod.Post);

        stopped.Body.Should().Be(new BackfillReport(3, 2, 1, 0, Complete: false, SyncErrors.NotConnected));
        var checkpoint = await new BackfillStore(_harness.PluginStore).ReadAsync(CancellationToken.None);
        checkpoint.Cursor.Should().Be("2");
        checkpoint.RunStartedAt.Should().NotBeNull();
        (await _harness.AdminCallAsync(PluginRoutes.Backfill, PluginRouteMethod.Get)).Body.Should().Be(
            new BackfillView(null, InProgress: true, null));

        await _harness.ConnectAsync(TimeSpan.FromHours(1));
        _harness.Server.Enqueue(VendorReplies.CustomerCreated);
        _harness.Server.Enqueue(VendorReplies.EmptyQuery);
        _harness.Server.Enqueue(VendorReplies.InvoiceCreated);
        _harness.Server.Enqueue(VendorReplies.EmptyQuery);
        _harness.Server.Enqueue(VendorReplies.InvoiceCreated);
        _harness.Host.Queries.Clear();
        var resumed = await _harness.AdminCallAsync(PluginRoutes.Backfill, PluginRouteMethod.Post);

        _harness.Host.Queries.First().Cursor.Should().Be("2");
        resumed.Body.Should().Be(new BackfillReport(2, 2, 0, 0, Complete: true, Error: null));
        (await new BackfillStore(_harness.PluginStore).ReadAsync(CancellationToken.None)).RunStartedAt.Should().BeNull();
    }

    /// <summary>One request reads a bounded number of pages; the next one resumes and finishes.</summary>
    [Fact]
    public async Task Run_IsBoundedPerRequest_AndTheNextRequestFinishes()
    {
        AddVoided(1, Backfill.MaxPagesPerRequest + 1);
        _harness.Host.PageLimit = 1;

        var first = await _harness.AdminCallAsync(PluginRoutes.Backfill, PluginRouteMethod.Post);
        var second = await _harness.AdminCallAsync(PluginRoutes.Backfill, PluginRouteMethod.Post);

        first.Body.Should().Be(new BackfillReport(Backfill.MaxPagesPerRequest, Backfill.MaxPagesPerRequest, 0, 0, Complete: false, Error: null));
        second.Body.Should().Be(new BackfillReport(1, 1, 0, 0, Complete: true, Error: null));
    }

    /// <summary>An invoice that needs the operator is recorded, and keeps the starting point so the next run reads it again.</summary>
    [Fact]
    public async Task FailedInvoice_KeepsTheStartingPointOfTheNextRun()
    {
        _harness.Host.Documents.Add(TestDocuments.Invoice(currency: "EUR"));

        var reply = await _harness.AdminCallAsync(PluginRoutes.Backfill, PluginRouteMethod.Post);

        reply.Body.Should().Be(new BackfillReport(1, 0, 0, 1, Complete: true, Error: null));
        (await new BackfillStore(_harness.PluginStore).ReadAsync(CancellationToken.None)).CompletedUpTo.Should().BeNull();
        (await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None))!.State.Should().Be(SyncState.NeedsMapping);
    }

    /// <summary>A page that holds an older state than an event already brought in does not overwrite it.</summary>
    [Fact]
    public async Task PageOlderThanAnEvent_IsSkipped()
    {
        await _harness.SendAsync(TestDocuments.Event(
            BillingDocumentEventKind.InvoiceVoided, TestDocuments.Invoice(BillingDocumentStatus.Voided, version: 5)));
        _harness.Host.Documents.Add(TestDocuments.Invoice(version: 3));

        var reply = await _harness.AdminCallAsync(PluginRoutes.Backfill, PluginRouteMethod.Post);

        reply.Body.Should().Be(new BackfillReport(1, 1, 0, 0, Complete: true, Error: null));
        _harness.Server.Requests.Should().BeEmpty("the older page is never written");
        var record = await _harness.Records.ReadInvoiceAsync(TestDocuments.InvoiceId, CancellationToken.None);
        record!.Version.Should().Be(5);
        record.State.Should().Be(SyncState.Skipped);
    }

    /// <summary>The full run forgets the checkpoint and reads every invoice again.</summary>
    [Fact]
    public async Task FullRun_ForgetsTheCheckpoint()
    {
        AddVoided(1, 2);
        await _harness.AdminCallAsync(PluginRoutes.Backfill, PluginRouteMethod.Post);
        _harness.Host.Queries.Clear();

        var reply = await _harness.AdminCallAsync(PluginRoutes.BackfillFull, PluginRouteMethod.Post);

        var query = _harness.Host.Queries.Should().ContainSingle().Subject;
        query.ChangedSince.Should().BeNull();
        query.Cursor.Should().BeNull();
        reply.Body.Should().Be(new BackfillReport(2, 2, 0, 0, Complete: true, Error: null));
    }

    /// <summary>A cursor the host no longer accepts restarts the run from its first page instead of failing for good.</summary>
    [Fact]
    public async Task RefusedCursor_RestartsTheRun()
    {
        AddVoided(1, 3);
        await new BackfillStore(_harness.PluginStore).SaveAsync(
            new BackfillCheckpoint { RunStartedAt = _harness.Clock.GetUtcNow(), Cursor = "not-a-cursor" }, CancellationToken.None);

        var reply = await _harness.AdminCallAsync(PluginRoutes.Backfill, PluginRouteMethod.Post);

        reply.Body.Should().Be(new BackfillReport(3, 3, 0, 0, Complete: true, Error: null));
    }

    /// <summary>A host that does not let the plugin read billing documents is answered 403, and nothing is written.</summary>
    [Fact]
    public async Task HostThatDenies_AnswersForbidden()
    {
        _harness.Host.Deny = true;

        var reply = await _harness.AdminCallAsync(PluginRoutes.Backfill, PluginRouteMethod.Post);

        reply.Status.Should().Be(403);
        (await new BackfillStore(_harness.PluginStore).ReadAsync(CancellationToken.None)).Should().Be(new BackfillCheckpoint());
    }

    /// <summary>Adds cancelled invoices, which are skipped without a call to QuickBooks.</summary>
    /// <param name="first">The first invoice id.</param>
    /// <param name="count">How many.</param>
    private void AddVoided(int first, int count)
    {
        for (var id = first; id < first + count; id++)
        {
            _harness.Host.Documents.Add(TestDocuments.Invoice(BillingDocumentStatus.Voided, id: id));
        }
    }
}
