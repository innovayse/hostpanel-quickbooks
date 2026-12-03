using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Security;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Security;

/// <summary>Token encryption at rest.</summary>
public sealed class TokenProtectorTests
{
    /// <summary>A value comes back unchanged, and is not readable in its protected form.</summary>
    [Fact]
    public void Protect_RoundTripsAndHidesTheValue()
    {
        var protector = new TokenProtector("secret-one");

        var stored = protector.Protect("refresh-token-value");

        stored.Should().NotContain("refresh-token-value");
        protector.TryUnprotect(stored).Should().Be("refresh-token-value");
        protector.Protect("refresh-token-value").Should().NotBe(stored, "every value gets a fresh nonce");
    }

    /// <summary>Another key, a changed value or a foreign format reads as nothing: the plugin fails closed.</summary>
    [Fact]
    public void TryUnprotect_RefusesWhatItCannotAuthenticate()
    {
        var stored = new TokenProtector("secret-one").Protect("refresh-token-value");
        var tampered = stored[..^4] + (stored[^4] == 'A' ? "B" : "A") + stored[^3..];

        new TokenProtector("secret-two").TryUnprotect(stored).Should().BeNull();
        new TokenProtector("secret-one").TryUnprotect(tampered).Should().BeNull();
        new TokenProtector("secret-one").TryUnprotect("plain-text").Should().BeNull();
        new TokenProtector("secret-one").TryUnprotect("v1.%%%").Should().BeNull();
    }
}
