using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.QuickBooksOnline.Tests.Support;

/// <summary>
/// A real Kestrel server on a random loopback port that replays scripted answers and records every request, the same
/// fixture the host uses for services it does not own, so the plugin's real HTTP pipeline is exercised.
/// Answers are served in order; once the queue is empty the last one keeps being served.
/// </summary>
public sealed class StubHttpServer : IAsyncDisposable
{
    /// <summary>The running application.</summary>
    private readonly WebApplication _app;

    /// <summary>The answers still to serve.</summary>
    private readonly ConcurrentQueue<StubReply> _replies = new();

    /// <summary>Every request received, in order.</summary>
    private readonly ConcurrentQueue<RecordedCall> _requests = new();

    /// <summary>The answer served when the queue is empty.</summary>
    private StubReply _lastReply = new(HttpStatusCode.NotFound, string.Empty);

    /// <summary>Initializes the server.</summary>
    /// <param name="app">The started application.</param>
    /// <param name="baseAddress">The address it listens on.</param>
    private StubHttpServer(WebApplication app, Uri baseAddress)
    {
        _app = app;
        BaseAddress = baseAddress;
    }

    /// <summary>Gets the address the server listens on, with a trailing slash.</summary>
    public Uri BaseAddress { get; }

    /// <summary>Gets the requests received so far.</summary>
    public IReadOnlyList<RecordedCall> Requests => [.. _requests];

    /// <summary>Starts a server on a free loopback port.</summary>
    /// <returns>The running server.</returns>
    public static async Task<StubHttpServer> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var app = builder.Build();
        StubHttpServer? server = null;
        app.Run(context => server!.ServeAsync(context));
        await app.StartAsync();

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        server = new StubHttpServer(app, new Uri(address.TrimEnd('/') + "/"));
        return server;
    }

    /// <summary>Queues a JSON answer with status 200.</summary>
    /// <param name="json">The body.</param>
    public void Enqueue(string json)
    {
        _replies.Enqueue(new StubReply(HttpStatusCode.OK, json));
    }

    /// <summary>Queues an answer.</summary>
    /// <param name="reply">The answer.</param>
    public void Enqueue(StubReply reply)
    {
        _replies.Enqueue(reply);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    /// <summary>Records a request and writes the next answer.</summary>
    /// <param name="context">The request.</param>
    /// <returns>A task that completes when answered.</returns>
    private async Task ServeAsync(HttpContext context)
    {
        using var reader = new StreamReader(context.Request.Body);
        var body = await reader.ReadToEndAsync();
        _requests.Enqueue(new RecordedCall(
            context.Request.Method,
            context.Request.Path + context.Request.QueryString.Value,
            body,
            context.Request.ContentType,
            context.Request.Headers.Authorization.FirstOrDefault()));

        if (_replies.TryDequeue(out var next))
        {
            _lastReply = next;
        }

        var reply = _lastReply;
        if (reply.Delay is { } delay)
        {
            try
            {
                await Task.Delay(delay, context.RequestAborted);
            }
            catch (OperationCanceledException)
            {
                // The caller gave up, which is what a delayed answer is for.
                return;
            }
        }

        context.Response.StatusCode = (int)reply.Status;
        if (reply.RetryAfterSeconds is { } seconds)
        {
            context.Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        context.Response.ContentType = reply.ContentType;
        await context.Response.Body.WriteAsync(Encoding.UTF8.GetBytes(reply.Body));
    }
}
