using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using Hostpanel.Sdk.Packaging.Manifest;
using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Endpoints;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Manifest;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Endpoints;
using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Settings;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests;

/// <summary><c>plugin.json</c> against the packaging rules the host applies and against the code it points at.</summary>
public sealed class ManifestTests
{
    /// <summary>How the registry reads a manifest.</summary>
    private static readonly JsonSerializerOptions ManifestJson = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>The structural rules of the packaging library hold.</summary>
    [Fact]
    public void Manifest_MeetsThePackagingRules()
    {
        var options = new PluginManifestOptions { ClientPermissionNames = new HashSet<string>(StringComparer.Ordinal) };

        PluginManifestChecker.Validate(ReadManifest(), options).Should().BeNull();
    }

    /// <summary>The id, type, version, entry point and secret settings match the code.</summary>
    [Fact]
    public void Manifest_MatchesTheCode()
    {
        var manifest = ReadManifest();
        var project = XDocument.Load(Path.Combine(
            Root(), "src", "Innovayse.Hostpanel.Plugins.QuickBooksOnline", "Innovayse.Hostpanel.Plugins.QuickBooksOnline.csproj"));

        manifest.Id.Should().Be(SettingKeys.PluginId);
        manifest.Type.Should().Be(PluginType.App);
        manifest.SdkVersion.Should().Be("1.0");
        manifest.Version.Should().Be(project.Descendants("Version").Single().Value);
        typeof(IPluginEndpoints).IsAssignableFrom(typeof(QuickBooksOnlinePlugin).Assembly.GetType(manifest.EntryPoint)).Should().BeTrue();
        foreach (var key in new[] { SettingKeys.ClientId, SettingKeys.ClientSecret, SettingKeys.WebhookVerifierToken })
        {
            manifest.GetSettings().Single(setting => setting.Key == key).Type.Should().Be(PluginSettingType.Secret);
        }
    }

    /// <summary>The routes declared are exactly the ones the plugin serves.</summary>
    [Fact]
    public void Manifest_DeclaresTheServedRoutesOnly()
    {
        var manifest = ReadManifest();

        manifest.Api.Admin.Select(route => (route.Method, route.Path)).Should().BeEquivalentTo(new[]
        {
            (PluginRouteMethod.Get, PluginRoutes.Connection),
            (PluginRouteMethod.Post, PluginRoutes.ConnectionStart),
            (PluginRouteMethod.Post, PluginRoutes.ConnectionDisconnect),
            (PluginRouteMethod.Get, PluginRoutes.Mappings),
            (PluginRouteMethod.Post, PluginRoutes.Mappings),
            (PluginRouteMethod.Post, PluginRoutes.MappingsRemove),
            (PluginRouteMethod.Get, PluginRoutes.TaxMappings),
            (PluginRouteMethod.Post, PluginRoutes.TaxMappings),
            (PluginRouteMethod.Post, PluginRoutes.TaxMappingsRemove),
            (PluginRouteMethod.Get, PluginRoutes.Backfill),
            (PluginRouteMethod.Post, PluginRoutes.Backfill),
            (PluginRouteMethod.Post, PluginRoutes.BackfillFull),
            (PluginRouteMethod.Get, PluginRoutes.ClientInvoices),
            (PluginRouteMethod.Post, PluginRoutes.ClientSync),
            (PluginRouteMethod.Post, PluginRoutes.ClientRetry),
        });
        manifest.Api.Callbacks.Select(route => (route.Method, route.Path)).Should().BeEquivalentTo(new[]
        {
            (PluginRouteMethod.Get, PluginRoutes.OAuthCallback),
            (PluginRouteMethod.Post, PluginRoutes.Webhooks),
        });
        manifest.Api.Client.Should().BeEmpty();
    }

    /// <summary>The capabilities the manifest declares are the interfaces the plugin class implements.</summary>
    [Fact]
    public void Manifest_DeclaresTheCapabilitiesTheClassImplements()
    {
        var manifest = ReadManifest();

        manifest.Capabilities.Should().BeEquivalentTo([PluginCapabilities.Endpoints, PluginCapabilities.AccountingSync]);
        typeof(IAccountingSyncPlugin).IsAssignableFrom(typeof(QuickBooksOnlinePlugin)).Should().BeTrue();
        typeof(IPluginEndpoints).IsAssignableFrom(typeof(QuickBooksOnlinePlugin)).Should().BeTrue();
    }

    /// <summary>The changelog has a section for the manifest version.</summary>
    [Fact]
    public void Changelog_HasASectionForTheVersion()
    {
        var changelog = File.ReadAllText(Path.Combine(Root(), "CHANGELOG.md"));

        changelog.Should().Contain($"## [{ReadManifest().Version}]");
    }

    /// <summary>Finds the repository root: the folder that holds both <c>plugin.json</c> and <c>CHANGELOG.md</c>.</summary>
    /// <returns>The folder.</returns>
    private static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "plugin.json")) && File.Exists(Path.Combine(dir.FullName, "CHANGELOG.md")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("The repository root was not found above the test output folder.");
    }

    /// <summary>Reads the manifest the way the registry does.</summary>
    /// <returns>The manifest.</returns>
    private static PluginManifest ReadManifest()
    {
        var text = File.ReadAllText(Path.Combine(Root(), "plugin.json"));
        return JsonSerializer.Deserialize<PluginManifest>(text, ManifestJson) ?? throw new InvalidDataException("plugin.json is empty.");
    }
}
