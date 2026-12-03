using Hostpanel.Sdk.Plugins.Accounting;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Connection;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Sync;

/// <summary>Creates the QuickBooks customer of a panel client, or updates it when the client's billing data changed.</summary>
public sealed class CustomerSync
{
    /// <summary>The authorized API runner.</summary>
    private readonly QuickBooksSession _session;

    /// <summary>The accounting API.</summary>
    private readonly IQuickBooksApi _api;

    /// <summary>The sync records.</summary>
    private readonly SyncRecordStore _records;

    /// <summary>Initializes the sync.</summary>
    /// <param name="session">The authorized API runner.</param>
    /// <param name="api">The accounting API.</param>
    /// <param name="records">The sync records.</param>
    public CustomerSync(QuickBooksSession session, IQuickBooksApi api, SyncRecordStore records)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(records);

        _session = session;
        _api = api;
        _records = records;
    }

    /// <summary>Makes sure the client's customer exists in QuickBooks and matches the billing party of the document.</summary>
    /// <param name="instance">The installation id.</param>
    /// <param name="client">The billing party of the document.</param>
    /// <param name="currency">The currency of the document; it becomes the customer's currency when the customer is created.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The QuickBooks customer id.</returns>
    /// <exception cref="NotConnectedException">Thrown when QuickBooks is not connected.</exception>
    /// <exception cref="VendorException">Thrown when QuickBooks refused or could not be reached.</exception>
    public async Task<string> EnsureAsync(string instance, BillingParty client, string currency, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(instance);
        ArgumentNullException.ThrowIfNull(client);

        var displayName = QboDocuments.DisplayName(client);
        var fingerprint = QboDocuments.CustomerFingerprint(displayName, client);
        var record = await _records.ReadClientAsync(client.ClientId, ct);

        if (record?.QboCustomerId is not { } customerId)
        {
            var created = await _session.RunAsync(
                session => _api.WriteAsync(
                    session,
                    QboEntity.Customer,
                    QboDocuments.NewCustomer(displayName, client, currency),
                    RequestIds.CustomerCreate(instance, client.ClientId),
                    operation: null,
                    ct),
                ct);
            var id = QboFields.Text(created, QboFields.Id) ?? throw new VendorException(VendorFault.InvalidReply);
            await _records.UpdateClientAsync(
                client.ClientId,
                current => (current ?? new ClientRecord()) with { QboCustomerId = id, Fingerprint = fingerprint },
                ct);
            return id;
        }

        if (record.Fingerprint == fingerprint)
        {
            return customerId;
        }

        await _session.RunAsync(
            async session =>
            {
                var current = await _api.ReadAsync(session, QboEntity.Customer, customerId, ct);
                var syncToken = QboFields.Text(current, QboFields.SyncToken) ?? throw new VendorException(VendorFault.InvalidReply);
                return await _api.WriteAsync(
                    session,
                    QboEntity.Customer,
                    QboDocuments.CustomerUpdate(customerId, syncToken, displayName, client),
                    RequestIds.CustomerUpdate(instance, client.ClientId, fingerprint),
                    operation: null,
                    ct);
            },
            ct);
        await _records.UpdateClientAsync(client.ClientId, current => (current ?? new ClientRecord()) with { Fingerprint = fingerprint }, ct);
        return customerId;
    }
}
