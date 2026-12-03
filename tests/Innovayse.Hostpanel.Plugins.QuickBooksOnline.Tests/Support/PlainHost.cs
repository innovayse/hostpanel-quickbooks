using Hostpanel.Sdk.Plugins.Host;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;

/// <summary>A host API of a host that does not offer the billing documents API (an older host, or a call that may not read them).</summary>
internal sealed class PlainHost : IPluginHostApi
{
    /// <inheritdoc />
    public Task<PluginClientProfile?> GetProfileAsync(CancellationToken ct)
    {
        return Task.FromResult<PluginClientProfile?>(null);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PluginClientService>> ListServicesAsync(CancellationToken ct)
    {
        return Task.FromResult<IReadOnlyList<PluginClientService>>([]);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PluginClientInvoice>> ListInvoicesAsync(CancellationToken ct)
    {
        return Task.FromResult<IReadOnlyList<PluginClientInvoice>>([]);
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
}
