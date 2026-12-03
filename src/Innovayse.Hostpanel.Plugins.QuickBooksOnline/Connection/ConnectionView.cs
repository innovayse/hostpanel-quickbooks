namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Connection;

/// <summary>The connection state the admin page shows. It never carries a token.</summary>
/// <param name="Connected">Whether a company is connected.</param>
/// <param name="RealmId">The company id, or <see langword="null"/>.</param>
/// <param name="ConnectedAt">When it was connected, or <see langword="null"/>.</param>
/// <param name="ReconnectBy">When the refresh token expires and the operator must connect again, or <see langword="null"/>.</param>
public sealed record ConnectionView(bool Connected, string? RealmId, DateTimeOffset? ConnectedAt, DateTimeOffset? ReconnectBy);
