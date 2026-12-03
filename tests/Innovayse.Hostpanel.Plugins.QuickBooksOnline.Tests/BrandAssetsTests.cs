using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests;

/// <summary>
/// The QuickBooks Online logo is the official one, unaltered, wherever the repository shows it.
/// </summary>
public sealed class BrandAssetsTests
{
    /// <summary>
    /// The SHA-256 of the logo's shapes, each written as its element name and its attributes sorted by name, one per
    /// line, in the order the official file lists them. It pins the path data and the colors of the file the logo was
    /// taken from, so a redrawn or recolored logo fails.
    /// </summary>
    private const string OfficialLogoDigest = "740047b374942a7b7b531cf3e96a94e22a4816199f3816c75b68ce8e8422df3d";

    /// <summary>
    /// The number of shapes of the official logo.
    /// </summary>
    private const int OfficialShapeCount = 14;

    /// <summary>
    /// The view box of the official logo.
    /// </summary>
    private const string OfficialViewBox = "0 0 661 106";

    /// <summary>
    /// The design sources that show the logo.
    /// </summary>
    private static readonly string[] DesignSources =
    [
        "quickbooks-cover.svg",
        "quickbooks-1-hero.svg",
    ];

    /// <summary>
    /// Finds the repository root: the nearest folder above the test output that holds a solution file.
    /// </summary>
    /// <returns>The repository root folder.</returns>
    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && folder.GetFiles("*.sln").Length == 0)
        {
            folder = folder.Parent;
        }

        return folder?.FullName
            ?? throw new InvalidOperationException("The repository root was not found above the test output.");
    }

    /// <summary>
    /// Reads the shapes that carry the logo: the paths and rectangles below the given element.
    /// </summary>
    /// <param name="scope">The element that holds the logo.</param>
    /// <returns>The element name and the attributes of each shape, in order.</returns>
    private static List<(string Name, List<(string Key, string Value)> Attributes)> Shapes(XElement scope)
    {
        return scope.Descendants()
            .Where(element => element.Name.LocalName is "path" or "rect")
            .Select(element => (
                element.Name.LocalName,
                element.Attributes()
                    .Select(attribute => (attribute.Name.LocalName, attribute.Value))
                    .OrderBy(attribute => attribute.LocalName, StringComparer.Ordinal)
                    .ToList()))
            .ToList();
    }

    /// <summary>
    /// Hashes the shapes the way <see cref="OfficialLogoDigest"/> was made.
    /// </summary>
    /// <param name="shapes">The shapes.</param>
    /// <returns>The lower case hexadecimal digest.</returns>
    private static string Digest(List<(string Name, List<(string Key, string Value)> Attributes)> shapes)
    {
        var builder = new StringBuilder();
        foreach (var (name, attributes) in shapes)
        {
            builder.Append(name);
            foreach (var (key, value) in attributes)
            {
                builder.Append('|').Append(key).Append('=').Append(value);
            }

            builder.Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()))).ToLowerInvariant();
    }

    /// <summary>
    /// The icon is the official logo with only a role and a title added to its root.
    /// </summary>
    [Fact]
    public void Icon_TheFile_IsTheOfficialLogoWithOnlyARoleAndATitleAdded()
    {
        var iconPath = Path.Combine(Root(), "src", "Innovayse.Hostpanel.Plugins.QuickBooksOnline", "assets", "icon.svg");
        var root = XDocument.Load(iconPath).Root ?? throw new InvalidOperationException("The icon has no root.");

        root.Attribute("role")?.Value.Should().Be("img");
        root.Attribute("viewBox")?.Value.Should().Be(OfficialViewBox);
        root.Elements().First().Name.LocalName.Should().Be("title");
        var shapes = Shapes(root);
        shapes.Should().HaveCount(OfficialShapeCount);
        Digest(shapes).Should().Be(OfficialLogoDigest);
    }

    /// <summary>
    /// Every design source carries the official shapes unchanged.
    /// </summary>
    [Fact]
    public void DesignSources_TheLogo_IsTheOfficialPathDataUnchanged()
    {
        foreach (var name in DesignSources)
        {
            var root = XDocument.Load(Path.Combine(Root(), "design", name)).Root!;
            var logo = root.Descendants().Single(element => element.Attribute("id")?.Value == "logo");

            Digest(Shapes(logo)).Should().Be(OfficialLogoDigest, because: name);
        }
    }

    /// <summary>
    /// The readme names where the logo came from.
    /// </summary>
    [Fact]
    public void Readme_TheBrandSection_NamesTheSourceOfTheLogo()
    {
        var readme = File.ReadAllText(Path.Combine(Root(), "README.md"));

        readme.Should().Contain("https://digitalasset.intuit.com/render/content/dam/intuit/ic/en_us/logos/quickbooks-signature-light-tally-logo-icom.svg");
    }
}
