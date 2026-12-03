using System.Net;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;

/// <summary>One scripted answer of <see cref="StubHttpServer"/>.</summary>
/// <param name="Status">The status code.</param>
/// <param name="Body">The body.</param>
/// <param name="ContentType">The media type.</param>
/// <param name="Delay">How long to wait before answering, to simulate a vendor that does not answer in time.</param>
/// <param name="RetryAfterSeconds">The <c>Retry-After</c> header in seconds, or <see langword="null"/> for none.</param>
public sealed record StubReply(
    HttpStatusCode Status,
    string Body,
    string ContentType = "application/json",
    TimeSpan? Delay = null,
    int? RetryAfterSeconds = null);
