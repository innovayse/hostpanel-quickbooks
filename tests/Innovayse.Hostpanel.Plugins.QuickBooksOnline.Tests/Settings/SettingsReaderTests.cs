using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Settings;
using Microsoft.Extensions.Configuration;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Settings;

/// <summary>Reading and validating the settings.</summary>
public sealed class SettingsReaderTests
{
    /// <summary>Valid settings are read, and the secrets print masked.</summary>
    [Fact]
    public void Read_ValidSettings_MasksTheSecrets()
    {
        var settings = SettingsReader.Read(Configuration(redirect: "https://panel.example/api/plugins/quickbooks-online/oauth/callback"));

        settings.Environment.Should().Be(QuickBooksEnvironment.Production);
        settings.ToString().Should().NotContain("test-secret").And.NotContain("test-verifier");
    }

    /// <summary>A redirect that is not https, or an unknown environment, is refused without echoing the value.</summary>
    [Theory]
    [InlineData("http://panel.example/callback", "production")]
    [InlineData("https://user:pw@panel.example/callback", "production")]
    [InlineData("https://panel.example/callback", "live")]
    public void Read_InvalidSettings_Throws(string redirect, string environment)
    {
        var read = () => SettingsReader.Read(Configuration(redirect, environment));

        read.Should().Throw<InvalidOperationException>().Which.Message.Should().NotContain("test-secret");
    }

    /// <summary>Builds a configuration as the host composes it.</summary>
    /// <param name="redirect">The redirect URI.</param>
    /// <param name="environment">The environment.</param>
    /// <returns>The configuration.</returns>
    private static IConfiguration Configuration(string redirect, string environment = "production")
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [SettingKeys.PathOf(SettingKeys.ClientId)] = "test-client-id",
                [SettingKeys.PathOf(SettingKeys.ClientSecret)] = "test-secret",
                [SettingKeys.PathOf(SettingKeys.WebhookVerifierToken)] = "test-verifier",
                [SettingKeys.PathOf(SettingKeys.RedirectUri)] = redirect,
                [SettingKeys.PathOf(SettingKeys.Environment)] = environment,
            })
            .Build();
    }
}
