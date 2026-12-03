using Hostpanel.Sdk.Plugins.Provisioning;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;

/// <summary>A transport that behaves like the host's: a client that never follows a redirect.</summary>
internal sealed class StubTransport : IPanelTransport
{
    /// <inheritdoc />
    public HttpClient CreateClient()
    {
        return new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
    }
}
