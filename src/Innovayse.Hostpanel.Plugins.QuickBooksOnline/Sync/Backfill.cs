using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Host;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>
/// Loads what the panel has into QuickBooks: the invoices that existed before the plugin was enabled, and whatever it missed
/// while it was disabled or an outage lasted. It reads invoices page by page through the host's billing documents API. The
/// checkpoint holds the cursor of the page it is on and, once a run is complete, the moment from which the next run reads, so
/// a run can stop and resume, and a later run reads only what changed. Every invoice takes the same path as an event, and
/// a version check keeps a page read while events arrive from overwriting a newer state.
/// </summary>
public sealed class Backfill
{
    /// <summary>The most pages one request reads (about 2000 invoices), so a request stays bounded; the next one resumes.</summary>
    public const int MaxPagesPerRequest = 20;

    /// <summary>
    /// How far before the start of a run the next run reads, so a change made while the run was reading, or a small clock
    /// difference between the panel and the plugin, is never missed. Reading an invoice again writes nothing.
    /// </summary>
    private static readonly TimeSpan Overlap = TimeSpan.FromMinutes(5);

    /// <summary>The per-invoice sync.</summary>
    private readonly ClientSync _sync;

    /// <summary>The checkpoint store.</summary>
    private readonly BackfillStore _store;

    /// <summary>The clock.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>The logger.</summary>
    private readonly ILogger _logger;

    /// <summary>Initializes the backfill.</summary>
    /// <param name="sync">The per-invoice sync.</param>
    /// <param name="store">The checkpoint store.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public Backfill(ClientSync sync, BackfillStore store, TimeProvider timeProvider, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(sync);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _sync = sync;
        _store = store;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Reads the checkpoint.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The checkpoint.</returns>
    public Task<BackfillCheckpoint> DescribeAsync(CancellationToken ct)
    {
        return _store.ReadAsync(ct);
    }

    /// <summary>Runs the backfill: resumes an unfinished run, or starts one from the last complete run.</summary>
    /// <param name="documents">The host's billing documents API.</param>
    /// <param name="full">Whether to forget the checkpoint and read every invoice from the start.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The report of this request.</returns>
    /// <exception cref="PluginHostAccessException">Thrown when the host does not let the plugin read billing documents.</exception>
    public async Task<BackfillReport> RunAsync(IPluginHostBillingDocumentsApi documents, bool full, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(documents);

        var checkpoint = full ? new BackfillCheckpoint() : await _store.ReadAsync(ct);
        if (checkpoint.RunStartedAt is null)
        {
            checkpoint = checkpoint with
            {
                RunStartedAt = _timeProvider.GetUtcNow(),
                RunChangedSince = checkpoint.CompletedUpTo,
                Cursor = null,
                RunFailed = 0,
            };
        }

        var processed = 0;
        var synced = 0;
        var pending = 0;
        var failed = 0;
        for (var pageNumber = 0; pageNumber < MaxPagesPerRequest; pageNumber++)
        {
            var failedBefore = failed;
            var page = await ReadPageAsync(documents, checkpoint, ct);
            foreach (var document in page.Documents)
            {
                var record = await _sync.SyncDocumentAsync(document, ct);
                processed++;
                switch (record.State)
                {
                    case SyncState.Synced or SyncState.Skipped:
                        synced++;
                        break;
                    case SyncState.Pending:
                        pending++;
                        break;
                    default:
                        failed++;
                        break;
                }

                if (record.State == SyncState.Pending)
                {
                    // QuickBooks is not reachable: stop on this page, so the next request reads it again.
                    await _store.SaveAsync(checkpoint with { RunFailed = checkpoint.RunFailed + failed - failedBefore }, ct);
                    _logger.LogWarning("QuickBooks Online backfill stopped: {ErrorCode}", record.LastError);
                    return new BackfillReport(processed, synced, pending, failed, Complete: false, record.LastError);
                }
            }

            checkpoint = checkpoint with { Cursor = page.NextCursor, RunFailed = checkpoint.RunFailed + failed - failedBefore };
            if (page.NextCursor is null)
            {
                return await FinishAsync(checkpoint, processed, synced, pending, failed, ct);
            }

            await _store.SaveAsync(checkpoint, ct);
        }

        return new BackfillReport(processed, synced, pending, failed, Complete: false, Error: null);
    }

    /// <summary>Reads the next page of the run; a cursor the host no longer accepts restarts the run from its first page.</summary>
    /// <param name="documents">The host's billing documents API.</param>
    /// <param name="checkpoint">The checkpoint of the run.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The page.</returns>
    private static async Task<BillingDocumentPage> ReadPageAsync(
        IPluginHostBillingDocumentsApi documents, BackfillCheckpoint checkpoint, CancellationToken ct)
    {
        var query = new BillingDocumentQuery(
            BillingDocumentKind.Invoice, checkpoint.RunChangedSince, checkpoint.Cursor, IPluginHostBillingDocumentsApi.MaxPageSize);
        try
        {
            return await documents.GetBillingDocumentsAsync(query, ct);
        }
        catch (ArgumentException) when (checkpoint.Cursor is not null)
        {
            return await documents.GetBillingDocumentsAsync(query with { Cursor = null }, ct);
        }
    }

    /// <summary>
    /// Ends a run that read its last page. The next run starts from this run's start, less the overlap, unless an invoice
    /// needs the operator: then the starting point stays, so the next run reads those invoices again once they are fixed.
    /// </summary>
    /// <param name="checkpoint">The checkpoint with the failures of the whole run.</param>
    /// <param name="processed">The invoices read in this request.</param>
    /// <param name="synced">The invoices synced in this request.</param>
    /// <param name="pending">The invoices waiting in this request.</param>
    /// <param name="failed">The invoices that need the operator in this request.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The report.</returns>
    private async Task<BackfillReport> FinishAsync(
        BackfillCheckpoint checkpoint, int processed, int synced, int pending, int failed, CancellationToken ct)
    {
        var completedUpTo = checkpoint.RunFailed == 0 ? checkpoint.RunStartedAt!.Value - Overlap : checkpoint.RunChangedSince;
        await _store.SaveAsync(
            new BackfillCheckpoint { CompletedUpTo = completedUpTo, LastRunAt = _timeProvider.GetUtcNow() }, ct);
        return new BackfillReport(processed, synced, pending, failed, Complete: true, Error: null);
    }
}
