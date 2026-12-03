using System.Globalization;
using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Host;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;

/// <summary>
/// The host API of an admin call, with the billing documents API the plugin reads: the test sets the documents, and the fake
/// pages them like the host does (ordered by document id, an opaque cursor, <c>ChangedSince</c>).
/// </summary>
internal sealed class FakeHost : IPluginHostBillingDocumentsApi
{
    /// <summary>Gets the invoices and credit notes the host holds.</summary>
    public List<BillingDocument> Documents { get; } = [];

    /// <summary>Gets or sets how many documents a page holds at most, below the size the plugin asks for; <c>0</c> uses the size asked for.</summary>
    public int PageLimit { get; set; }

    /// <summary>Gets or sets when each document last changed, by document id; a document that is not listed changed at the start of time.</summary>
    public Dictionary<int, DateTimeOffset> ChangedAt { get; } = [];

    /// <summary>Gets or sets whether the host refuses to let the plugin read billing documents.</summary>
    public bool Deny { get; set; }

    /// <summary>Gets every query the plugin sent, in order.</summary>
    public List<BillingDocumentQuery> Queries { get; } = [];

    /// <inheritdoc />
    public Task<BillingDocumentPage> GetBillingDocumentsAsync(BillingDocumentQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (Deny)
        {
            throw new PluginHostAccessException(PluginHostAccessFailure.NotAllowed);
        }

        Queries.Add(query);
        var size = PageLimit > 0 ? Math.Min(PageLimit, query.PageSize) : query.PageSize;
        var after = query.Cursor is null ? 0 : ReadCursor(query.Cursor);
        var matching = Documents
            .Where(document => document.Kind == query.Kind && document.DocumentId > after)
            .Where(document => query.ChangedSince is not { } since || ChangedAt.GetValueOrDefault(document.DocumentId) >= since)
            .OrderBy(document => document.DocumentId)
            .ToList();
        var page = matching.Take(size).ToList();
        var next = matching.Count > page.Count ? page[^1].DocumentId.ToString(CultureInfo.InvariantCulture) : null;
        return Task.FromResult(new BillingDocumentPage(page, next));
    }

    /// <inheritdoc />
    public Task<PluginClientProfile?> GetProfileAsync(CancellationToken ct)
    {
        throw new NotSupportedException("The plugin reads billing documents, not the client profile.");
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PluginClientService>> ListServicesAsync(CancellationToken ct)
    {
        throw new NotSupportedException("The plugin never reads services.");
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PluginClientInvoice>> ListInvoicesAsync(CancellationToken ct)
    {
        throw new NotSupportedException("The plugin reads billing documents, not the 50 most recent invoices.");
    }

    /// <inheritdoc />
    public Task<PluginSshAccess> IssueSshAccessAsync(int serviceId, string label, CancellationToken ct)
    {
        throw new NotSupportedException("The plugin never issues SSH access.");
    }

    /// <inheritdoc />
    public Task RevokeSshAccessAsync(int serviceId, Guid keyId, CancellationToken ct)
    {
        throw new NotSupportedException("The plugin never revokes SSH access.");
    }

    /// <summary>Reads the document id a cursor of this fake stands for.</summary>
    /// <param name="cursor">The cursor.</param>
    /// <returns>The id after which the page starts.</returns>
    private static int ReadCursor(string cursor)
    {
        return int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : throw new ArgumentException("The cursor is not one this query issued.", nameof(cursor));
    }
}
