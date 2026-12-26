using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Skua.Core.Models.Servers;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Skua.Ruffle;

/// <summary>
/// Serves the game page on the loopback interface, and gives it what a browser page can't do itself:
/// fetching game files from another site and opening TCP connections to the game servers.
/// </summary>
public sealed partial class GameServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly HttpClient _http = new(new SocketsHttpHandler { UseCookies = false }) { Timeout = TimeSpan.FromMinutes(5) };
    private readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    private readonly string _origin;
    private readonly HashSet<string> _gameServers;

    [GeneratedRegex(@"^(?:[a-z0-9-]+\.)*(?:aq|artix)\.com$", RegexOptions.IgnoreCase)]
    private static partial Regex GameHost();

    public string PageUrl => $"{_origin}/?t={_token}";

    public GameServer(int port, RuffleFlash flash, IEnumerable<Server> servers, string backgroundConfig)
    {
        _origin = $"http://localhost:{port}";
        _gameServers = servers.Select(s => $"{s.IP}:{s.Port}").ToHashSet();

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(o => o.ListenLocalhost(port));
        _app = builder.Build();

        // Other sites open in any browser can reach this port too. Requiring our own host name
        // stops DNS rebinding; the sockets, which control the game, also need the token.
        _app.Use(async (context, next) =>
        {
            if (context.Request.Host.Value != $"localhost:{port}")
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            // Browsers require this isolation for the shared memory used by the bridge.
            context.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
            context.Response.Headers["Cross-Origin-Embedder-Policy"] = "require-corp";
            await next(context);
        });
        _app.UseWebSockets();
        PhysicalFileProvider files = new(Path.Combine(AppContext.BaseDirectory, "www"));
        _app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        _app.UseStaticFiles(new StaticFileOptions { FileProvider = files, ServeUnknownFileTypes = true });

        _app.MapGet("/servers", () => _gameServers);
        _app.MapGet("/background-config.json", () => File.Exists(backgroundConfig) ? Results.File(backgroundConfig) : Results.NotFound());
        _app.MapMethods("/game/{host}/{**path}", new[] { "GET", "POST" }, FetchAsync);
        _app.Map("/bridge", context => WithSocketAsync(context, socket => flash.RunAsync(socket, _app.Lifetime.ApplicationStopping)));
        _app.Map("/connect/{host}/{port:int}", ConnectAsync);
    }

    public Task StartAsync()
    {
        return _app.StartAsync();
    }

    private async Task FetchAsync(HttpContext context, string host, string? path)
    {
        if (!GameHost().IsMatch(host))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        // Use the raw target: the decoded route value would lose escapes in file names.
        string rawTarget = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestFeature>()!.RawTarget;
        string target = rawTarget[$"/game/{host}/".Length..];
        using HttpRequestMessage request = new(new HttpMethod(context.Request.Method), $"https://{host}/{target}");
        if (HttpMethods.IsPost(context.Request.Method))
        {
            request.Content = new StreamContent(context.Request.Body);
            if (context.Request.ContentType is string type)
                request.Content.Headers.TryAddWithoutValidation("Content-Type", type);
        }
        request.Headers.TryAddWithoutValidation("User-Agent", context.Request.Headers.UserAgent.ToString());
        // The game identifies the character with these when it asks for the bank.
        foreach (string name in new[] { "ccid", "token" })
        {
            if (context.Request.Headers.TryGetValue(name, out var value))
                request.Headers.TryAddWithoutValidation(name, value.ToString());
        }

        try
        {
            using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, context.RequestAborted);
            context.Response.StatusCode = (int)response.StatusCode;
            context.Response.ContentType = response.Content.Headers.ContentType?.ToString();
            context.Response.ContentLength = response.Content.Headers.ContentLength;
            context.Response.Headers.CacheControl = response.Headers.CacheControl?.ToString();
            await response.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
        }
        catch (HttpRequestException) when (!context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
        }
        catch (OperationCanceledException)
        {
            // The page dropped the request.
        }
    }

    private async Task ConnectAsync(HttpContext context)
    {
        string host = (string)context.GetRouteValue("host")!;
        int port = int.Parse((string)context.GetRouteValue("port")!);
        if (!_gameServers.Contains($"{host}:{port}"))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await WithSocketAsync(context, async socket =>
        {
            using CancellationTokenSource closed = CancellationTokenSource.CreateLinkedTokenSource(_app.Lifetime.ApplicationStopping);
            using TcpClient client = new() { NoDelay = true };
            try
            {
                await client.ConnectAsync(host, port, closed.Token);
                NetworkStream stream = client.GetStream();
                await Task.WhenAny(ToGameAsync(socket, stream, closed.Token), ToPageAsync(stream, socket, closed.Token));
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException)
            {
                // Closing the page's socket below tells the game it's disconnected.
            }
            closed.Cancel();
        });
    }

    private static async Task ToGameAsync(WebSocket from, NetworkStream to, CancellationToken token)
    {
        byte[] buffer = new byte[16 * 1024];
        while (true)
        {
            ValueWebSocketReceiveResult part = await from.ReceiveAsync(buffer.AsMemory(), token);
            if (part.MessageType == WebSocketMessageType.Close)
                return;
            await to.WriteAsync(buffer.AsMemory(0, part.Count), token);
        }
    }

    private static async Task ToPageAsync(NetworkStream from, WebSocket to, CancellationToken token)
    {
        byte[] buffer = new byte[16 * 1024];
        int count;
        while ((count = await from.ReadAsync(buffer, token)) > 0)
            await to.SendAsync(buffer.AsMemory(0, count), WebSocketMessageType.Binary, true, token);
        await to.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, token);
    }

    private async Task WithSocketAsync(HttpContext context, Func<WebSocket, Task> use)
    {
        if (context.Request.Headers.Origin != _origin || context.Request.Query["t"] != _token)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();
        await use(socket);
    }

    public async ValueTask DisposeAsync()
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(3));
        await _app.StopAsync(limit.Token);
        await _app.DisposeAsync();
        _http.Dispose();
    }
}
