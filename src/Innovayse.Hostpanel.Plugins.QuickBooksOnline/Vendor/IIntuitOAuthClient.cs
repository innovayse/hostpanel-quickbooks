namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

/// <summary>The Intuit OAuth 2.0 token endpoint operations.</summary>
public interface IIntuitOAuthClient
{
    /// <summary>Exchanges an authorization code for tokens.</summary>
    /// <param name="code">The code from the redirect.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The tokens.</returns>
    /// <exception cref="VendorException">Thrown when Intuit refused the code or could not be reached.</exception>
    Task<TokenSet> ExchangeCodeAsync(string code, CancellationToken ct);

    /// <summary>Refreshes the tokens; the answer carries the refresh token to keep from now on.</summary>
    /// <param name="refreshToken">The current refresh token.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The new tokens.</returns>
    /// <exception cref="VendorException">Thrown when Intuit refused the token or could not be reached.</exception>
    Task<TokenSet> RefreshAsync(string refreshToken, CancellationToken ct);

    /// <summary>Revokes a refresh token, which ends the connection on Intuit's side.</summary>
    /// <param name="refreshToken">The refresh token.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A task that completes when Intuit accepted the revocation.</returns>
    /// <exception cref="VendorException">Thrown when Intuit refused or could not be reached.</exception>
    Task RevokeAsync(string refreshToken, CancellationToken ct);
}
