using Hostpanel.Sdk.Plugins.Diagnostics;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

/// <summary>The tokens one OAuth grant answered. The tokens print as <c>***</c>.</summary>
/// <param name="AccessToken">The bearer access token.</param>
/// <param name="RefreshToken">The refresh token; Intuit may rotate it on every refresh, so the newest one is kept.</param>
/// <param name="AccessExpiresAt">When the access token expires.</param>
/// <param name="RefreshExpiresAt">When the refresh token expires.</param>
public sealed partial record TokenSet(
    [property: SecretMember] string AccessToken,
    [property: SecretMember] string RefreshToken,
    DateTimeOffset AccessExpiresAt,
    DateTimeOffset RefreshExpiresAt);
