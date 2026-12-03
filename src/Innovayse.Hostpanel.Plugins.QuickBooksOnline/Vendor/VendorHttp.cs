using System.Net;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Http;
using Hostpanel.Sdk.Plugins.Provisioning;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Vendor;

/// <summary>
/// Sends one request to Intuit through the host transport with a deadline, checks where the answer came from and reads
/// its body with a limit. A transport failure becomes <see cref="VendorFault.Unreachable"/>; the status is returned as is.
/// </summary>
public sealed class VendorHttp
{
    /// <summary>The largest body read from Intuit.</summary>
    private const int MaxBodyBytes = 512 * 1024;

    /// <summary>The host transport, the only way out to the network.</summary>
    private readonly IPanelTransport _transport;

    /// <summary>The SDK helper for deadlines, final host checks and bounded reads.</summary>
    private readonly PluginHttp _http;

    /// <summary>The deadline of the send and of the read.</summary>
    private readonly TimeSpan _timeout;

    /// <summary>The clock, which turns an absolute <c>Retry-After</c> date into a wait.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes the sender.</summary>
    /// <param name="transport">The host transport.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="timeout">The deadline of the send and of the read.</param>
    public VendorHttp(IPanelTransport transport, TimeProvider timeProvider, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);

        _transport = transport;
        _http = new PluginHttp(timeProvider);
        _timeProvider = timeProvider;
        _timeout = timeout;
    }

    /// <summary>Sends a request and reads the answer.</summary>
    /// <param name="request">The request; disposed by the caller.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The status, the body and how long Intuit asked the caller to wait (<c>Retry-After</c>), if it did.</returns>
    /// <exception cref="VendorException">Thrown when Intuit could not be reached or answered from elsewhere.</exception>
    public async Task<(HttpStatusCode Status, byte[] Body, TimeSpan? RetryAfter)> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var origin = request.RequestUri ?? throw new ArgumentException("The request has no address.", nameof(request));

        try
        {
            using var client = _transport.CreateClient();
            using var response = await _http.SendAsync(client, request, _timeout, ct);
            PluginHttp.EnsureFinalHost(response, origin);
            var body = await _http.ReadBoundedAsync(response, MaxBodyBytes, _timeout, ct);
            return (response.StatusCode, body, ReadRetryAfter(response));
        }
        catch (PluginHttpException exception) when (exception.Fault is PluginHttpFault.TooLarge or PluginHttpFault.UnexpectedHost)
        {
            throw new VendorException(VendorFault.InvalidReply);
        }
        catch (PluginHttpException)
        {
            throw new VendorException(VendorFault.Unreachable);
        }
        catch (HttpRequestException)
        {
            // The host's address guard or the handler refused the call; the inner text can name the address.
            throw new VendorException(VendorFault.Unreachable);
        }
    }

    /// <summary>Reads the <c>Retry-After</c> header, which is a number of seconds or a date.</summary>
    /// <param name="response">The answer.</param>
    /// <returns>The wait, or <see langword="null"/> when the header is absent or not usable.</returns>
    private TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        var wait = header?.Delta ?? (header?.Date is { } date ? date - _timeProvider.GetUtcNow() : null);
        return wait is { } value && value > TimeSpan.Zero ? value : null;
    }
}
