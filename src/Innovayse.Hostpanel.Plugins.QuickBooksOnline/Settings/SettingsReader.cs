using Microsoft.Extensions.Configuration;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Settings;

/// <summary>Reads and validates the plugin settings from the configuration the host composes for the plugin.</summary>
public static class SettingsReader
{
    /// <summary>The longest credential accepted; a longer value is a paste mistake, not a credential.</summary>
    private const int MaxCredentialLength = 256;

    /// <summary>Reads the settings.</summary>
    /// <param name="configuration">The plugin configuration.</param>
    /// <returns>The validated settings.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when a setting is missing or invalid. The message names the setting, never its value.
    /// </exception>
    public static QuickBooksSettings Read(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var clientId = ReadRequiredCredential(configuration, SettingKeys.ClientId);
        var clientSecret = ReadRequiredCredential(configuration, SettingKeys.ClientSecret);
        var verifier = ReadOptionalCredential(configuration, SettingKeys.WebhookVerifierToken);

        var redirectText = configuration[SettingKeys.PathOf(SettingKeys.RedirectUri)]?.Trim();
        if (!Uri.TryCreate(redirectText, UriKind.Absolute, out var redirectUri)
            || redirectUri.Scheme != Uri.UriSchemeHttps
            || redirectUri.UserInfo.Length > 0
            || redirectUri.Fragment.Length > 0)
        {
            throw new InvalidOperationException(
                $"The '{SettingKeys.RedirectUri}' setting must be an absolute https address without user info or fragment.");
        }

        var environment = configuration[SettingKeys.PathOf(SettingKeys.Environment)]?.Trim() switch
        {
            SettingKeys.ProductionValue => QuickBooksEnvironment.Production,
            SettingKeys.SandboxValue => QuickBooksEnvironment.Sandbox,
            _ => throw new InvalidOperationException(
                $"The '{SettingKeys.Environment}' setting must be '{SettingKeys.SandboxValue}' or '{SettingKeys.ProductionValue}'."),
        };

        return new QuickBooksSettings(clientId, clientSecret, redirectUri, verifier, environment);
    }

    /// <summary>Reads a credential that must be set.</summary>
    /// <param name="configuration">The plugin configuration.</param>
    /// <param name="key">The setting key.</param>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the value is missing or not a credential.</exception>
    private static string ReadRequiredCredential(IConfiguration configuration, string key)
    {
        return ReadOptionalCredential(configuration, key)
            ?? throw new InvalidOperationException($"The '{key}' setting is required.");
    }

    /// <summary>Reads a credential that may be empty.</summary>
    /// <param name="configuration">The plugin configuration.</param>
    /// <param name="key">The setting key.</param>
    /// <returns>The value, or <see langword="null"/> when it is empty.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the value is not a credential.</exception>
    private static string? ReadOptionalCredential(IConfiguration configuration, string key)
    {
        var value = configuration[SettingKeys.PathOf(key)]?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (value.Length > MaxCredentialLength || !value.All(IsVisibleAscii))
        {
            throw new InvalidOperationException($"The '{key}' setting is not a valid Intuit credential.");
        }

        return value;
    }

    /// <summary>Whether a character is visible ASCII.</summary>
    /// <param name="character">The character.</param>
    /// <returns><see langword="true"/> for a visible ASCII character.</returns>
    private static bool IsVisibleAscii(char character)
    {
        return character is > ' ' and <= '~';
    }
}
