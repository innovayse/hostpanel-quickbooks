namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Connection;

/// <summary>The connection as it is kept in the plugin store; both tokens are encrypted by <c>TokenProtector</c>.</summary>
public sealed record StoredConnection
{
    /// <summary>Gets the QuickBooks company (realm) id.</summary>
    public required string RealmId { get; init; }

    /// <summary>Gets the encrypted access token.</summary>
    public required string AccessToken { get; init; }

    /// <summary>Gets the encrypted refresh token.</summary>
    public required string RefreshToken { get; init; }

    /// <summary>Gets when the access token expires.</summary>
    public required DateTimeOffset AccessExpiresAt { get; init; }

    /// <summary>Gets when the refresh token expires.</summary>
    public required DateTimeOffset RefreshExpiresAt { get; init; }

    /// <summary>Gets when the operator connected the company.</summary>
    public required DateTimeOffset ConnectedAt { get; init; }
}
