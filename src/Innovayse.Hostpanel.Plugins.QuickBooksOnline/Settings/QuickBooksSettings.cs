using Hostpanel.Sdk.Plugins.Diagnostics;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Settings;

/// <summary>The validated settings of the plugin. The secrets print as <c>***</c>.</summary>
/// <param name="ClientId">The OAuth client id.</param>
/// <param name="ClientSecret">The OAuth client secret.</param>
/// <param name="RedirectUri">The absolute https redirect URI registered on the Intuit app.</param>
/// <param name="WebhookVerifierToken">The webhook verifier token, or <see langword="null"/> when webhooks are not set up.</param>
/// <param name="Environment">The Intuit environment.</param>
public sealed partial record QuickBooksSettings(
    [property: SecretMember] string ClientId,
    [property: SecretMember] string ClientSecret,
    Uri RedirectUri,
    [property: SecretMember] string? WebhookVerifierToken,
    QuickBooksEnvironment Environment);
