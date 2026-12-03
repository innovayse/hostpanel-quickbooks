namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Settings;

/// <summary>The setting keys of <c>plugin.json</c> and the configuration path the host stores them under.</summary>
public static class SettingKeys
{
    /// <summary>The plugin id, as in <c>plugin.json</c>.</summary>
    public const string PluginId = "quickbooks-online";

    /// <summary>The OAuth client id of the operator's Intuit app.</summary>
    public const string ClientId = "clientId";

    /// <summary>The OAuth client secret of the operator's Intuit app.</summary>
    public const string ClientSecret = "clientSecret";

    /// <summary>The redirect URI registered on the Intuit app: the address of the plugin's OAuth callback route.</summary>
    public const string RedirectUri = "redirectUri";

    /// <summary>The webhook verifier token of the Intuit app.</summary>
    public const string WebhookVerifierToken = "webhookVerifierToken";

    /// <summary>The environment: <see cref="SandboxValue"/> or <see cref="ProductionValue"/>.</summary>
    public const string Environment = "environment";

    /// <summary>The <see cref="Environment"/> value of the sandbox.</summary>
    public const string SandboxValue = "sandbox";

    /// <summary>The <see cref="Environment"/> value of production.</summary>
    public const string ProductionValue = "production";

    /// <summary>Builds the configuration path of a setting.</summary>
    /// <param name="key">The setting key.</param>
    /// <returns>The path, <c>integration:{id}:{key}</c>.</returns>
    public static string PathOf(string key)
    {
        return $"integration:{PluginId}:{key}";
    }
}
