using System.Text.Json;
using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Host;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>
/// The entry point of the sync. A billing event from the host, a page of a backfill and a manual sync of one client all end
/// in <see cref="InvoiceSync"/>, which is idempotent per invoice, so the three can overlap without writing a document twice.
/// </summary>
public sealed class ClientSync
{
    /// <summary>The most pages a scan for one client reads before it gives up, so one request stays bounded.</summary>
    public const int MaxScanPages = 1000;

    /// <summary>The panel status words, camelCase as the host's JSON writes enums.</summary>
    private static readonly JsonNamingPolicy Words = JsonNamingPolicy.CamelCase;

    /// <summary>The invoice step.</summary>
    private readonly InvoiceSync _invoices;

    /// <summary>The sync records.</summary>
    private readonly SyncRecordStore _records;

    /// <summary>The logger.</summary>
    private readonly ILogger _logger;

    /// <summary>Initializes the sync.</summary>
    /// <param name="invoices">The invoice step.</param>
    /// <param name="records">The sync records.</param>
    /// <param name="logger">The logger.</param>
    public ClientSync(InvoiceSync invoices, SyncRecordStore records, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(invoices);
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(logger);

        _invoices = invoices;
        _records = records;
        _logger = logger;
    }

    /// <summary>
    /// Takes in one billing event from the host's outbox. Every event of an invoice carries the whole invoice, so the kind
    /// only decides whether there is anything to do: an invoice event syncs the invoice as it now stands (the kind of change
    /// does not matter, which makes a repeated, late or unknown kind harmless), and a credit note is not booked.
    /// </summary>
    /// <param name="billingEvent">The event.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when the invoice is in QuickBooks or is known not to need writing.</returns>
    /// <exception cref="SyncDeferredException">
    /// Thrown when QuickBooks could not be reached or is not connected, so the host delivers the event again.
    /// </exception>
    public async Task HandleEventAsync(BillingDocumentEvent billingEvent, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(billingEvent);
        ArgumentNullException.ThrowIfNull(billingEvent.Document);

        var document = billingEvent.Document;
        if (document.Kind != BillingDocumentKind.Invoice)
        {
            _logger.LogDebug("QuickBooks Online sync ignored a {Kind} event of document {DocumentId}", document.Kind, document.DocumentId);
            return;
        }

        var record = await _invoices.SyncAsync(document, ct);

        // A record taken in from a newer version is not this event's to wait for.
        if (record.State == SyncState.Pending && record.Version == document.Version)
        {
            throw new SyncDeferredException(record.LastError ?? SyncErrors.VendorUnavailable);
        }
    }

    /// <summary>Syncs one invoice the host read, for a backfill page.</summary>
    /// <param name="document">The invoice as the host shows it now.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The saved record.</returns>
    public Task<InvoiceSyncRecord> SyncDocumentAsync(BillingDocument document, CancellationToken ct)
    {
        return _invoices.SyncAsync(document, ct);
    }

    /// <summary>
    /// Syncs a client's invoices, or one of them, reading them page by page through the host's billing documents API. The API
    /// has no client filter, so the scan reads the pages in invoice id order and keeps the client's invoices; looking for one
    /// invoice stops at its id.
    /// </summary>
    /// <param name="clientId">The panel client id, from the admin page context the host verified.</param>
    /// <param name="documents">The host's billing documents API.</param>
    /// <param name="onlyInvoiceId">The one invoice to sync (a manual retry), or <see langword="null"/> for all.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The report, or <see langword="null"/> when <paramref name="onlyInvoiceId"/> is not one of the client's invoices.</returns>
    public async Task<ClientSyncReport?> SyncClientAsync(
        int clientId, IPluginHostBillingDocumentsApi documents, int? onlyInvoiceId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(documents);

        var found = false;
        var done = false;
        var synced = 0;
        var pending = 0;
        var failed = 0;
        string? error = null;
        string? cursor = null;

        for (var pageNumber = 0; !done; pageNumber++)
        {
            if (pageNumber >= MaxScanPages)
            {
                error = SyncErrors.ScanLimitReached;
                break;
            }

            var page = await documents.GetBillingDocumentsAsync(
                new BillingDocumentQuery(BillingDocumentKind.Invoice, ChangedSince: null, cursor, IPluginHostBillingDocumentsApi.MaxPageSize),
                ct);
            foreach (var document in page.Documents)
            {
                if (onlyInvoiceId is { } only && document.DocumentId > only)
                {
                    done = true;
                    break;
                }

                if (onlyInvoiceId is { } wanted && document.DocumentId != wanted)
                {
                    continue;
                }

                if (document.Client.ClientId == clientId)
                {
                    found = true;
                    switch ((await _invoices.SyncAsync(document, ct)).State)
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
                }

                if (onlyInvoiceId is not null)
                {
                    done = true;
                    break;
                }
            }

            cursor = page.NextCursor;
            done |= cursor is null;
        }

        return onlyInvoiceId is not null && !found ? null : new ClientSyncReport(error, synced, pending, failed);
    }

    /// <summary>Lists the client's invoices with their sync state, from the records the sync keeps.</summary>
    /// <param name="clientId">The panel client id.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The rows, newest invoice first.</returns>
    public async Task<IReadOnlyList<InvoiceStatusRow>> DescribeAsync(int clientId, CancellationToken ct)
    {
        return (await _records.ListInvoicesAsync(clientId, ct))
            .OrderByDescending(record => record.InvoiceId)
            .Select(record => new InvoiceStatusRow(
                record.InvoiceId,
                record.Total,
                record.Currency ?? string.Empty,
                record.PanelStatus ?? string.Empty,
                Words.ConvertName(record.State.ToString()),
                record.QboInvoiceId,
                record.LastError,
                record.LastAttemptAt))
            .ToList();
    }
}
