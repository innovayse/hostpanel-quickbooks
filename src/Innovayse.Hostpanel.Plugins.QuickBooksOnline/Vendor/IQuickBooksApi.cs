using System.Text.Json.Nodes;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

/// <summary>The QuickBooks Online accounting API operations the sync uses.</summary>
public interface IQuickBooksApi
{
    /// <summary>Runs a query that selects at most one entity.</summary>
    /// <param name="session">The company and token.</param>
    /// <param name="entity">The entity the query selects.</param>
    /// <param name="query">The query, built by the plugin from validated values only.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The first entity, or <see langword="null"/> when none matched.</returns>
    /// <exception cref="VendorException">Thrown when the call failed.</exception>
    Task<JsonObject?> QueryOneAsync(ApiSession session, QboEntity entity, string query, CancellationToken ct);

    /// <summary>Reads one entity by id.</summary>
    /// <param name="session">The company and token.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="id">The QuickBooks id.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The entity.</returns>
    /// <exception cref="VendorException">Thrown when the call failed.</exception>
    Task<JsonObject> ReadAsync(ApiSession session, QboEntity entity, string id, CancellationToken ct);

    /// <summary>
    /// Creates or updates an entity (a body with <c>Id</c> and <c>SyncToken</c> updates), or runs an operation such as
    /// <c>void</c>. The request id makes a retry of the same write return the first result instead of writing twice.
    /// </summary>
    /// <param name="session">The company and token.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="body">The entity body.</param>
    /// <param name="requestId">The idempotency key, at most 50 characters, unique per company and write.</param>
    /// <param name="operation">An operation such as <c>void</c>, or <see langword="null"/> for a create or update.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The entity as QuickBooks stored it.</returns>
    /// <exception cref="VendorException">Thrown when the call failed.</exception>
    Task<JsonObject> WriteAsync(
        ApiSession session, QboEntity entity, JsonObject body, string requestId, string? operation, CancellationToken ct);
}
