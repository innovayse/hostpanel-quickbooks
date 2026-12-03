using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Settings;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

/// <summary>
/// The Intuit addresses the plugin calls. The OAuth addresses are those of Intuit's OpenID discovery document
/// (<c>https://developer.api.intuit.com/.well-known/openid_configuration</c>); the accounting API bases are those of the
/// QuickBooks Online REST documentation.
/// </summary>
public static class IntuitEndpoints
{
    /// <summary>The OAuth 2.0 authorization endpoint the operator is sent to.</summary>
    public static readonly Uri Authorize = new("https://appcenter.intuit.com/connect/oauth2");

    /// <summary>The OAuth 2.0 token endpoint (code exchange and refresh).</summary>
    public static readonly Uri Token = new("https://oauth.platform.intuit.com/oauth2/v1/tokens/bearer");

    /// <summary>The OAuth 2.0 revocation endpoint.</summary>
    public static readonly Uri Revoke = new("https://developer.api.intuit.com/v2/oauth2/tokens/revoke");

    /// <summary>The scope of the accounting API.</summary>
    public const string AccountingScope = "com.intuit.quickbooks.accounting";

    /// <summary>
    /// The API minor version every request names. Intuit retired the minor versions below 75 in 2025, so this is the
    /// lowest one it still accepts; see the README for how to raise it.
    /// </summary>
    public const string MinorVersion = "75";

    /// <summary>The accounting API base of production.</summary>
    private static readonly Uri ProductionApi = new("https://quickbooks.api.intuit.com/");

    /// <summary>The accounting API base of the sandbox.</summary>
    private static readonly Uri SandboxApi = new("https://sandbox-quickbooks.api.intuit.com/");

    /// <summary>Answers the accounting API base of an environment.</summary>
    /// <param name="environment">The environment.</param>
    /// <returns>The origin, with a trailing slash.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown for an unknown environment.</exception>
    public static Uri ApiOrigin(QuickBooksEnvironment environment)
    {
        return environment switch
        {
            QuickBooksEnvironment.Production => ProductionApi,
            QuickBooksEnvironment.Sandbox => SandboxApi,
            _ => throw new ArgumentOutOfRangeException(nameof(environment), environment, "Unknown environment."),
        };
    }
}
