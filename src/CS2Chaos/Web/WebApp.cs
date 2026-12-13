using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using CS2Chaos.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CS2Chaos.Web;

/// <summary>
/// Local Kestrel server: static overlay/panel pages, REST control API, a state WebSocket and the CS2 GSI endpoint.
/// Listens on 127.0.0.1 only.
/// </summary>
public static class WebApp
{
    public static readonly TimeSpan PushInterval = TimeSpan.FromMilliseconds(200);

    public static readonly JsonSerializerOptions Json = CreateJson();

    private static JsonSerializerOptions CreateJson()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        o.Converters.Add(new JsonStringEnumConverter());
        return o;
    }

    public static WebApplication Build(IAppControl app, int port, string webRoot)
    {
        var root = Path.GetFullPath(webRoot);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = Array.Empty<string>(),
            ContentRootPath = root,
            WebRootPath = root,
        });
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });

        var web = builder.Build();
        var log = web.Logger;

        // Last-resort guard: anything that escapes a handler becomes 500 { error } instead of an empty 500.
        web.Use(async (ctx, next) =>
        {
            try { await next(ctx); }
            catch (Exception ex) when (!ctx.Response.HasStarted && ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Unhandled error for {Path}", ctx.Request.Path);
                ctx.Response.Clear();
                ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
                await ctx.Response.WriteAsJsonAsync(new { error = ex.Message }, Json);
            }
        });

        // Local-only guard against DNS rebinding and cross-site requests from pages in the streamer's browser:
        // the Host must be ours, and state-changing requests / socket upgrades that carry an Origin must come
        // from our own pages. Requests without Origin (CS2's GSI POST, curl) pass.
        web.Use(async (ctx, next) =>
        {
            if (!IsAllowed(ctx.Request, port))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            await next(ctx);
        });

        web.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(root),
            // OBS caches aggressively; always revalidate so page updates show up.
            OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache",
        });
        web.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });

        web.MapGet("/", () => Results.Redirect("/panel.html"));

        // A screen layer as a picture for the overlay (drawn the same way as over the game). Pictures never change
        // for the same address, so the overlay keeps them cached.
        web.MapGet("/screen/{kind}/{seed:int}/{step:int}.png", (string kind, int seed, int step, int? w, int? h) =>
            Guard(log, () =>
            {
                if (!Enum.TryParse<CS2Chaos.Effects.ScreenKind>(kind, ignoreCase: false, out var k) || step is < 0 or > 999)
                    return Results.NotFound();
                var png = CS2Chaos.Screen.ScreenPainter.Png(k, seed, step, Math.Clamp(w ?? 1920, 64, 3840), Math.Clamp(h ?? 1080, 64, 2160));
                return Results.File(png, "image/png");
            }));

        // The quick-time event now, painted as over the game (the overlay adds ?k=<its key> so a new picture is fetched).
        web.MapGet("/qte.png", () =>
            Guard(log, () =>
            {
                if (app.GetState().Qte is not { } v) return Results.NotFound();
                using var bmp = CS2Chaos.Screen.QtePainter.Paint(v, CS2Chaos.Screen.QtePainter.Width, CS2Chaos.Screen.QtePainter.Height);
                using var ms = new MemoryStream();
                bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                return Results.File(ms.ToArray(), "image/png");
            }));

        // Ad Break for the overlay: the same pictures as over the game, as an MJPEG stream (an <img> plays it, no codecs
        // needed in OBS). Ends a moment after the ad does.
        web.MapGet("/ad.mjpg", async (HttpContext ctx) =>
        {
            ctx.Response.ContentType = "multipart/x-mixed-replace; boundary=frame";
            ctx.Response.Headers.CacheControl = "no-cache, no-store";
            var ct = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, web.Lifetime.ApplicationStopping).Token;
            int last = -1, missing = 0;
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var f = app.AdJpeg();
                    if (f is null)
                    {
                        if (++missing > 25) break; // the ad is over
                    }
                    else
                    {
                        missing = 0;
                        if (f.Value.Frame != last)
                        {
                            last = f.Value.Frame;
                            var head = System.Text.Encoding.ASCII.GetBytes(
                                $"--frame\r\nContent-Type: image/jpeg\r\nContent-Length: {f.Value.Jpeg.Length}\r\n\r\n");
                            await ctx.Response.Body.WriteAsync(head, ct);
                            await ctx.Response.Body.WriteAsync(f.Value.Jpeg, ct);
                            await ctx.Response.Body.WriteAsync("\r\n"u8.ToArray(), ct);
                            await ctx.Response.Body.FlushAsync(ct);
                        }
                    }
                    await Task.Delay(40, ct);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException) { }
        });

        web.MapPost("/api/shield", () => Guard(log, () => Results.Json(new { ended = app.UseShield() }, Json)));

        web.Map("/ws", ctx => StateSocket(ctx, app, web.Lifetime.ApplicationStopping, log));

        web.MapPost("/gsi", async (HttpContext ctx) =>
        {
            if (ctx.Request.ContentLength > MaxGsiBody) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            var limit = ctx.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (limit is { IsReadOnly: false }) limit.MaxRequestBodySize = MaxGsiBody; // covers chunked bodies
            string body;
            try
            {
                using var reader = new StreamReader(ctx.Request.Body);
                body = await reader.ReadToEndAsync(ctx.RequestAborted);
            }
            catch (BadHttpRequestException)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }
            return Guard(log, () => { app.OnGsi(body); return Results.Ok(); });
        });

        web.MapPost("/api/vote/start", () => Guard(log, () => { app.StartVoting(); return Results.Ok(); }));
        web.MapPost("/api/vote/pause", () => Guard(log, () => { app.PauseVoting(); return Results.Ok(); }));
        web.MapPost("/api/vote/skip", () => Guard(log, () => { app.SkipRound(); return Results.Ok(); }));

        // Literal segment wins over the {id} parameter, so "stop-all" is never treated as an effect id.
        web.MapPost("/api/effects/stop-all", () => Guard(log, () => { app.StopAll(); return Results.Ok(); }));
        web.MapPost("/api/effects/{id}/fire", (string id) =>
            Guard(log, () => Results.Json(new { result = app.Fire(id) }, Json)));

        web.MapGet("/api/settings", () => Guard(log, () => Results.Json(app.GetSettings(), Json)));
        web.MapPut("/api/settings", (AppSettings s) => Guard(log, () => { app.SaveSettings(s); return Results.Ok(); }));

        web.MapGet("/api/audio-devices", () => Guard(log, () => Results.Json(app.AudioDevices(), Json)));
        web.MapPost("/api/gsi/install", () => Guard(log, () => Results.Json(new { path = app.InstallGsi() }, Json)));
        web.MapGet("/api/binds", () => Guard(log, () => Results.Json(app.Binds(), Json)));

        web.MapPost("/api/console/install", () => Guard(log, () => Results.Json(app.ConsoleInstall(), Json)));
        web.MapPost("/api/console/test", () => Guard(log, () => { app.ConsoleTest(); return Results.Ok(); }));
        web.MapPost("/api/console/confirm", () => Guard(log, () => { app.ConsoleConfirm(); return Results.Ok(); }));

        return web;
    }

    public const int MaxGsiBody = 1 << 20;

    private static bool IsAllowed(HttpRequest req, int port)
    {
        var host = req.Host.Value;
        bool hostOk = string.Equals(host, $"127.0.0.1:{port}", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(host, $"localhost:{port}", StringComparison.OrdinalIgnoreCase);
        // CS2's HTTP client may send the Host without a port. Only for the GSI route: a port-less Host
        // still names the loopback address, so it is no DNS-rebinding risk there.
        if (!hostOk && req.Path.Equals("/gsi", StringComparison.OrdinalIgnoreCase))
            hostOk = string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);
        if (!hostOk) return false;

        bool safe = HttpMethods.IsGet(req.Method) || HttpMethods.IsHead(req.Method);
        bool upgrade = string.Equals(req.Headers.Upgrade.ToString(), "websocket", StringComparison.OrdinalIgnoreCase);
        if (safe && !upgrade) return true;

        var origin = req.Headers.Origin;
        if (origin.Count == 0) return true;
        var o = origin.ToString();
        return string.Equals(o, $"http://127.0.0.1:{port}", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(o, $"http://localhost:{port}", StringComparison.OrdinalIgnoreCase);
    }

    private static IResult Guard(ILogger log, Func<IResult> action)
    {
        try { return action(); }
        catch (Exception ex) when (ex is FormatException or UserInputException)
        {
            // The user can fix these (bad key, wrong step): say what is wrong instead of a server error.
            return Results.Json(new { error = ex.Message }, Json, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "App control call failed");
            return Results.Json(new { error = ex.Message }, Json, statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static async Task StateSocket(HttpContext ctx, IAppControl app, CancellationToken stopping, ILogger log)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stopping, ctx.RequestAborted);
        var ct = cts.Token;

        // Drain incoming frames so a client close is noticed promptly; ends the push loop when the client goes away.
        var receive = Task.Run(async () =>
        {
            var buf = new byte[1024];
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var r = await ws.ReceiveAsync(buf, ct);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException) { }
            finally { cts.Cancel(); }
        });

        try
        {
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                byte[]? payload = null;
                try { payload = JsonSerializer.SerializeToUtf8Bytes(app.GetState(), Json); }
                catch (Exception ex) { log.LogWarning(ex, "GetState failed; skipping frame"); }

                if (payload is not null)
                    await ws.SendAsync(payload, WebSocketMessageType.Text, endOfMessage: true, ct);

                await Task.Delay(PushInterval, ct);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException) { }
        finally
        {
            if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                try
                {
                    using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                    await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", closeCts.Token);
                }
                catch (Exception ex) when (ex is OperationCanceledException or WebSocketException) { }
            }
            // Give the client a moment to answer the close handshake, then stop the reader.
            await Task.WhenAny(receive, Task.Delay(TimeSpan.FromSeconds(1)));
            cts.Cancel();
            await receive;
        }
    }
}
