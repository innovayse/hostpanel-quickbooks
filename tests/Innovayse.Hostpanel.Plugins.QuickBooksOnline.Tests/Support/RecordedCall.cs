namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;

/// <summary>A request <see cref="StubHttpServer"/> received.</summary>
/// <param name="Method">The HTTP method.</param>
/// <param name="PathAndQuery">The path with its query string.</param>
/// <param name="Body">The body text.</param>
/// <param name="ContentType">The request media type.</param>
/// <param name="Authorization">The authorization header, or <see langword="null"/>.</param>
public sealed record RecordedCall(string Method, string PathAndQuery, string Body, string? ContentType, string? Authorization);
