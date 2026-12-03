using Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Connection;

/// <summary>A readable connection: the company and its decrypted tokens.</summary>
/// <param name="RealmId">The QuickBooks company (realm) id.</param>
/// <param name="Tokens">The tokens; they print as <c>***</c>.</param>
/// <param name="ConnectedAt">When the operator connected the company.</param>
public sealed record ActiveConnection(string RealmId, TokenSet Tokens, DateTimeOffset ConnectedAt);
