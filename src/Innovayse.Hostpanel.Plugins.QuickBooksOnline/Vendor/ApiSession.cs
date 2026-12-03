using Hostpanel.Sdk.Plugins.Diagnostics;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

/// <summary>What one accounting API call needs: the company and a valid access token, which prints as <c>***</c>.</summary>
/// <param name="RealmId">The QuickBooks company (realm) id.</param>
/// <param name="AccessToken">The bearer access token.</param>
public sealed partial record ApiSession(string RealmId, [property: SecretMember] string AccessToken);
