using System.Globalization;
using System.Text.Json.Nodes;
using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Connection;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Mapping;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>
/// Brings one panel invoice into QuickBooks: the customer, the invoice with one line per panel line and its tax code, each
/// payment with its own amount and date, each refund as a refund receipt with its own amount and date, and a void once
/// cancelled. The panel document is the whole truth, so an event, a backfill page and a manual retry all take the same path
/// and an event that arrives twice, or late, changes nothing. Each step is written with its own request id and its
/// QuickBooks id is saved before the next step runs, so a retry resumes where the last attempt stopped and never writes a
/// document twice. The sync is one way: it never changes panel data.
/// </summary>
public sealed class InvoiceSync
{
    /// <summary>The QuickBooks operation that voids an invoice.</summary>
    private const string VoidOperation = "void";

    /// <summary>The authorized API runner.</summary>
    private readonly QuickBooksSession _session;

    /// <summary>The accounting API.</summary>
    private readonly IQuickBooksApi _api;

    /// <summary>The customer step.</summary>
    private readonly CustomerSync _customers;

    /// <summary>The operator's currency mappings.</summary>
    private readonly MappingStore _mappings;

    /// <summary>The operator's tax mappings.</summary>
    private readonly TaxMappingStore _taxMappings;

    /// <summary>The sync records.</summary>
    private readonly SyncRecordStore _records;

    /// <summary>The installation id.</summary>
    private readonly InstanceIdentity _instance;

    /// <summary>The clock.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>The logger.</summary>
    private readonly ILogger _logger;

    /// <summary>Initializes the sync.</summary>
    /// <param name="session">The authorized API runner.</param>
    /// <param name="api">The accounting API.</param>
    /// <param name="customers">The customer step.</param>
    /// <param name="mappings">The operator's currency mappings.</param>
    /// <param name="taxMappings">The operator's tax mappings.</param>
    /// <param name="records">The sync records.</param>
    /// <param name="instance">The installation id.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public InvoiceSync(
        QuickBooksSession session,
        IQuickBooksApi api,
        CustomerSync customers,
        MappingStore mappings,
        TaxMappingStore taxMappings,
        SyncRecordStore records,
        InstanceIdentity instance,
        TimeProvider timeProvider,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(customers);
        ArgumentNullException.ThrowIfNull(mappings);
        ArgumentNullException.ThrowIfNull(taxMappings);
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _session = session;
        _api = api;
        _customers = customers;
        _mappings = mappings;
        _taxMappings = taxMappings;
        _records = records;
        _instance = instance;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Syncs one invoice and records the outcome; a failure is recorded on the invoice, never thrown.</summary>
    /// <param name="document">The panel invoice as it stands now.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>
    /// The saved record; the record kept as it was when the document is stale (its version is lower than one already taken in).
    /// </returns>
    public async Task<InvoiceSyncRecord> SyncAsync(BillingDocument document, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Kind != BillingDocumentKind.Invoice)
        {
            throw new ArgumentException("Only an invoice is synced.", nameof(document));
        }

        var existing = await _records.ReadInvoiceAsync(document.DocumentId, ct);
        if (existing is not null && document.Version < existing.Version)
        {
            _logger.LogInformation(
                "QuickBooks Online sync of invoice {InvoiceId} ignored a stale version {Version} (kept {KeptVersion})",
                document.DocumentId,
                document.Version,
                existing.Version);
            return existing;
        }

        var record = (existing ?? new InvoiceSyncRecord
        {
            ClientId = document.Client.ClientId,
            InvoiceId = document.DocumentId,
            State = SyncState.Pending,
        }) with
        {
            Version = document.Version,
            Number = document.Number,
            Total = document.Total,
            Currency = document.Currency,
            PanelStatus = StatusWord(document.Status),
            Attempts = (existing?.Attempts ?? 0) + 1,
            LastAttemptAt = _timeProvider.GetUtcNow(),
        };

        try
        {
            record = await RunStepsAsync(document, record, ct);
        }
        catch (Exception exception) when (SyncFailure.From(exception) is { } failure)
        {
            _logger.LogWarning(
                "QuickBooks Online sync of invoice {InvoiceId} stopped: {ErrorCode}", document.DocumentId, failure.Code);
            record = record with { State = failure.State, LastError = failure.Code };
        }

        await _records.SaveInvoiceAsync(record, ct);
        return record;
    }

    /// <summary>Runs the steps the invoice's state needs, saving the record after each write.</summary>
    /// <param name="document">The panel invoice.</param>
    /// <param name="record">The record so far.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The final record of this attempt.</returns>
    private async Task<InvoiceSyncRecord> RunStepsAsync(BillingDocument document, InvoiceSyncRecord record, CancellationToken ct)
    {
        var instance = await _instance.GetAsync(ct);
        if (document.Status == BillingDocumentStatus.Voided)
        {
            return record.QboInvoiceId is null
                ? record with { State = SyncState.Skipped, LastError = null }
                : await CancelAsync(instance, document, record, ct);
        }

        if (record.Voided)
        {
            return record with { State = SyncState.Failed, LastError = SyncErrors.ReopenedAfterVoid };
        }

        var mapping = await _mappings.FindAsync(document.Currency, ct)
            ?? throw new MappingMissingException(SyncErrors.CurrencyNotMapped);
        var taxCodes = TaxCodes.Resolve(document, mapping, await _taxMappings.ListAsync(ct));
        var customerId = await _customers.EnsureAsync(instance, document.Client, document.Currency, ct);

        record = await EnsureInvoiceAsync(instance, customerId, document, mapping, taxCodes, record, ct);
        if (record.State == SyncState.Failed)
        {
            return record;
        }

        record = await BookPaymentsAsync(instance, customerId, document, mapping, record, ct);
        record = await BookRefundsAsync(instance, customerId, document, mapping, record, ct);

        var now = _timeProvider.GetUtcNow();
        return document.Payments.Any(payment => payment.IsReversal)
            ? record with { State = SyncState.NeedsReview, LastError = SyncErrors.PaymentReversalNotBooked, SyncedAt = now }
            : record with { State = SyncState.Synced, LastError = null, SyncedAt = now };
    }

    /// <summary>Creates the QuickBooks invoice, or brings its lines in line with the panel.</summary>
    /// <param name="instance">The installation id.</param>
    /// <param name="customerId">The QuickBooks customer id.</param>
    /// <param name="document">The panel invoice.</param>
    /// <param name="mapping">The currency mapping.</param>
    /// <param name="taxCodes">The resolved tax code of every line.</param>
    /// <param name="record">The record so far.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The record with the invoice id, or a failed record.</returns>
    private async Task<InvoiceSyncRecord> EnsureInvoiceAsync(
        string instance,
        string customerId,
        BillingDocument document,
        CurrencyMapping mapping,
        IReadOnlyList<string?> taxCodes,
        InvoiceSyncRecord record,
        CancellationToken ct)
    {
        var fingerprint = QboDocuments.InvoiceFingerprint(document, taxCodes);
        if (record.QboInvoiceId is null)
        {
            var id = await FindExistingInvoiceAsync(customerId, document.DocumentId, ct)
                ?? await WriteAsync(
                    QboEntity.Invoice,
                    QboDocuments.NewInvoice(customerId, document, mapping, taxCodes),
                    RequestIds.InvoiceCreate(instance, document.DocumentId),
                    ct);
            record = record with { QboInvoiceId = id, SyncedFingerprint = fingerprint };
            await _records.SaveInvoiceAsync(record, ct);
            return record;
        }

        if (record.SyncedFingerprint == fingerprint)
        {
            return record;
        }

        if (record.Payments.Count > 0)
        {
            return record with { State = SyncState.Failed, LastError = SyncErrors.TotalChangedAfterPayment };
        }

        var qboInvoiceId = record.QboInvoiceId;
        await _session.RunAsync(
            async session =>
            {
                var current = await _api.ReadAsync(session, QboEntity.Invoice, qboInvoiceId, ct);
                return await _api.WriteAsync(
                    session,
                    QboEntity.Invoice,
                    QboDocuments.InvoiceUpdate(qboInvoiceId, SyncTokenOf(current), document, mapping, taxCodes),
                    RequestIds.InvoiceRevision(instance, document.DocumentId, fingerprint),
                    operation: null,
                    ct);
            },
            ct);
        record = record with { SyncedFingerprint = fingerprint };
        await _records.SaveInvoiceAsync(record, ct);
        return record;
    }

    /// <summary>Books every payment of the invoice that is not booked yet, each with its own amount and date.</summary>
    /// <param name="instance">The installation id.</param>
    /// <param name="customerId">The QuickBooks customer id.</param>
    /// <param name="document">The panel invoice.</param>
    /// <param name="mapping">The currency mapping.</param>
    /// <param name="record">The record, with a QuickBooks invoice id.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The record with the payments booked.</returns>
    private async Task<InvoiceSyncRecord> BookPaymentsAsync(
        string instance, string customerId, BillingDocument document, CurrencyMapping mapping, InvoiceSyncRecord record, CancellationToken ct)
    {
        var payments = document.Payments
            .Where(payment => !payment.IsReversal && !record.Payments.ContainsKey(payment.PaymentId))
            .OrderBy(payment => payment.ReceivedAt)
            .ThenBy(payment => payment.PaymentId);
        foreach (var payment in payments)
        {
            var id = await WriteAsync(
                QboEntity.Payment,
                QboDocuments.Payment(customerId, record.QboInvoiceId!, document, payment, mapping),
                RequestIds.Payment(instance, payment.PaymentId),
                ct);
            record = record.WithPayment(payment.PaymentId, id);
            await _records.SaveInvoiceAsync(record, ct);
        }

        return record;
    }

    /// <summary>Books every refund of the invoice that is not booked yet as a refund receipt with the refund's own amount and date.</summary>
    /// <param name="instance">The installation id.</param>
    /// <param name="customerId">The QuickBooks customer id.</param>
    /// <param name="document">The panel invoice.</param>
    /// <param name="mapping">The currency mapping.</param>
    /// <param name="record">The record.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The record with the refunds booked.</returns>
    private async Task<InvoiceSyncRecord> BookRefundsAsync(
        string instance, string customerId, BillingDocument document, CurrencyMapping mapping, InvoiceSyncRecord record, CancellationToken ct)
    {
        var refunds = document.Refunds
            .Where(refund => !record.Refunds.ContainsKey(refund.RefundId))
            .OrderBy(refund => refund.RefundedAt)
            .ThenBy(refund => refund.RefundId);
        foreach (var refund in refunds)
        {
            var id = await WriteAsync(
                QboEntity.RefundReceipt,
                QboDocuments.Refund(customerId, document, refund, mapping),
                RequestIds.Refund(instance, refund.RefundId),
                ct);
            record = record.WithRefund(refund.RefundId, id);
            await _records.SaveInvoiceAsync(record, ct);
        }

        return record;
    }

    /// <summary>Voids the QuickBooks invoice of a cancelled panel invoice, unless its payment is already booked.</summary>
    /// <param name="instance">The installation id.</param>
    /// <param name="document">The panel invoice.</param>
    /// <param name="record">The record, with a QuickBooks invoice id.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The final record.</returns>
    private async Task<InvoiceSyncRecord> CancelAsync(string instance, BillingDocument document, InvoiceSyncRecord record, CancellationToken ct)
    {
        if (record.Payments.Count > 0)
        {
            return record with { State = SyncState.Failed, LastError = SyncErrors.CancelledAfterPayment };
        }

        if (!record.Voided && record.QboInvoiceId is { } qboInvoiceId)
        {
            await _session.RunAsync(
                async session =>
                {
                    var current = await _api.ReadAsync(session, QboEntity.Invoice, qboInvoiceId, ct);
                    return await _api.WriteAsync(
                        session,
                        QboEntity.Invoice,
                        QboDocuments.Void(qboInvoiceId, SyncTokenOf(current)),
                        RequestIds.InvoiceVoid(instance, document.DocumentId),
                        VoidOperation,
                        ct);
                },
                ct);
        }

        return record with { Voided = true, State = SyncState.Synced, LastError = null, SyncedAt = _timeProvider.GetUtcNow() };
    }

    /// <summary>
    /// Looks for an invoice an earlier attempt created whose id was not saved (the answer was lost), by its document
    /// number and customer, so a lost answer never leads to a second invoice once the request id has expired.
    /// </summary>
    /// <param name="customerId">The QuickBooks customer id.</param>
    /// <param name="invoiceId">The panel invoice id.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The QuickBooks invoice id, or <see langword="null"/>.</returns>
    private async Task<string?> FindExistingInvoiceAsync(string customerId, int invoiceId, CancellationToken ct)
    {
        // The document number is built from an integer only, so the query carries no outside text.
        var query = $"select * from Invoice where DocNumber = '{QboDocuments.InvoiceNumber(invoiceId)}'";
        var found = await _session.RunAsync(session => _api.QueryOneAsync(session, QboEntity.Invoice, query, ct), ct);
        if (found is null)
        {
            return null;
        }

        var customer = found["CustomerRef"]?["value"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        var id = QboFields.Text(found, QboFields.Id);
        return customer == customerId && QuickBooksApi.IsEntityId(id) ? id : null;
    }

    /// <summary>Writes a new document and answers its id.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="body">The body.</param>
    /// <param name="requestId">The idempotency key.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The QuickBooks id.</returns>
    private async Task<string> WriteAsync(QboEntity entity, JsonObject body, string requestId, CancellationToken ct)
    {
        var written = await _session.RunAsync(
            session => _api.WriteAsync(session, entity, body, requestId, operation: null, ct), ct);
        return QboFields.Text(written, QboFields.Id) ?? throw new VendorException(VendorFault.InvalidReply);
    }

    /// <summary>Reads the sync token an update must echo.</summary>
    /// <param name="entity">The entity as read.</param>
    /// <returns>The sync token.</returns>
    /// <exception cref="VendorException">Thrown when it is missing.</exception>
    private static string SyncTokenOf(JsonObject entity)
    {
        return QboFields.Text(entity, QboFields.SyncToken) ?? throw new VendorException(VendorFault.InvalidReply);
    }

    /// <summary>Writes a panel status as a camelCase word.</summary>
    /// <param name="status">The status.</param>
    /// <returns>The word, for example <c>partiallyRefunded</c>.</returns>
    private static string StatusWord(BillingDocumentStatus status)
    {
        var name = status.ToString();
        return string.Create(CultureInfo.InvariantCulture, $"{char.ToLowerInvariant(name[0])}{name[1..]}");
    }
}
