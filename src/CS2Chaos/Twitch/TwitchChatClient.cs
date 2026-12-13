using System.Net.WebSockets;
using System.Text;

namespace CS2Chaos.Twitch;

public sealed class TwitchChatClient : IAsyncDisposable
{
    private static readonly Uri Endpoint = new("wss://irc-ws.chat.twitch.tv:443");
    private static readonly TimeSpan[] DefaultBackoff =
        { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10) };

    private readonly string channel;
    private readonly Func<Uri, CancellationToken, Task<WebSocket>> connect;
    private readonly TimeSpan[] backoff;
    private readonly CancellationTokenSource disposeCts = new();
    private readonly StringBuilder buffer = new();
    private volatile bool connected;

    public TwitchChatClient(string channel) : this(channel, null, null) { }

    public TwitchChatClient(string channel, Func<Uri, CancellationToken, Task<WebSocket>>? connect, TimeSpan[]? backoff)
    {
        this.channel = NormalizeChannel(channel);
        this.connect = connect ?? DefaultConnect;
        this.backoff = backoff is { Length: > 0 } ? backoff : DefaultBackoff;
    }

    public bool Connected => connected;
    public event Action<ChatMessage>? Message;

    public static string NormalizeChannel(string raw) => (raw ?? "").Trim().TrimStart('#').Trim().ToLowerInvariant();

    private static async Task<WebSocket> DefaultConnect(Uri uri, CancellationToken ct)
    {
        var ws = new ClientWebSocket();
        try { await ws.ConnectAsync(uri, ct).ConfigureAwait(false); }
        catch { ws.Dispose(); throw; }
        return ws;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, disposeCts.Token);
        var token = linked.Token;
        var attempt = 0;
        while (!token.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(token, () => attempt = 0).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch { /* fall through to backoff */ }
            connected = false;
            if (token.IsCancellationRequested) break;
            var delay = backoff[Math.Min(attempt, backoff.Length - 1)];
            attempt++;
            try { await Task.Delay(delay, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
        connected = false;
    }

    private async Task RunOnceAsync(CancellationToken ct, Action onConnected)
    {
        buffer.Clear();
        using var ws = await connect(Endpoint, ct).ConfigureAwait(false);
        try
        {
            Task Send(string line) => SendAsync(ws, line, ct);
            // Tags tell shared-chat messages from other channels apart (source-room-id); see IrcParser.
            await Send("CAP REQ :twitch.tv/tags").ConfigureAwait(false);
            await Send("NICK justinfan" + Random.Shared.Next(10000, 100000)).ConfigureAwait(false);
            await Send("JOIN #" + channel).ConfigureAwait(false);

            var buf = new byte[8192];
            var decoder = Encoding.UTF8.GetDecoder();
            var chars = new char[Encoding.UTF8.GetMaxCharCount(buf.Length)];
            while (!ct.IsCancellationRequested)
            {
                var r = await ws.ReceiveAsync(buf, ct).ConfigureAwait(false);
                if (r.MessageType == WebSocketMessageType.Close) return;
                var n = decoder.GetChars(buf, 0, r.Count, chars, 0, flush: false);
                var wasConnected = connected;
                await ProcessChunkAsync(new string(chars, 0, n), Send).ConfigureAwait(false);
                if (connected && !wasConnected) onConnected();
            }
        }
        finally
        {
            connected = false;
            try { ws.Abort(); } catch { }
        }
    }

    private static Task SendAsync(WebSocket ws, string line, CancellationToken ct)
        => ws.SendAsync(Encoding.UTF8.GetBytes(line), WebSocketMessageType.Text, true, ct);

    /// <summary>Feeds received text (any frame split) into the line buffer and handles each complete line.</summary>
    public async Task ProcessChunkAsync(string chunk, Func<string, Task> send)
    {
        buffer.Append(chunk);
        while (true)
        {
            var text = buffer.ToString();
            var idx = text.IndexOf("\r\n", StringComparison.Ordinal);
            if (idx < 0) break;
            buffer.Remove(0, idx + 2);
            await ProcessLineAsync(text[..idx], send).ConfigureAwait(false);
        }
    }

    private async Task ProcessLineAsync(string line, Func<string, Task> send)
    {
        if (line.Length == 0) return;
        if (IrcParser.IsPing(line, out var payload))
        {
            await send(payload.Length > 0 ? "PONG " + payload : "PONG").ConfigureAwait(false);
            return;
        }
        var msg = IrcParser.ParsePrivmsg(line);
        if (msg is not null)
        {
            var handlers = Message;
            if (handlers is null) return;
            foreach (Action<ChatMessage> h in handlers.GetInvocationList())
            {
                try { h(msg); } catch { /* subscriber errors must not break the reader */ }
            }
            return;
        }
        if (IsNumeric(line, "366")) connected = true;
    }

    private static bool IsNumeric(string line, string code)
    {
        var s = line;
        if (s.StartsWith('@')) { var sp = s.IndexOf(' '); if (sp < 0) return false; s = s[(sp + 1)..]; }
        if (s.StartsWith(':')) { var sp = s.IndexOf(' '); if (sp < 0) return false; s = s[(sp + 1)..]; }
        return s.StartsWith(code + " ", StringComparison.Ordinal);
    }

    public ValueTask DisposeAsync()
    {
        try { disposeCts.Cancel(); } catch { }
        connected = false;
        return ValueTask.CompletedTask;
    }
}
