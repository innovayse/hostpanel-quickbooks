namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Endpoints;

/// <summary>The answer of starting a connection; the admin page opens <see cref="Url"/> (<c>openUrlFrom: "url"</c>).</summary>
/// <param name="Url">The Intuit authorization address.</param>
public sealed record ConnectionStartView(string Url);
