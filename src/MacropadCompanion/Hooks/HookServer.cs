using System.Net;
using System.Net.Sockets;
using System.Text;
using MacropadCompanion.Core.Status;
using MacropadCompanion.Logging;

namespace MacropadCompanion.Hooks;

/// <summary>
/// Takes the HTTP hooks of Claude Code on 127.0.0.1 only (design 01, chapter 6; D-030). Reads the request line,
/// the headers and a body of the stated length, and nothing more. Every event is answered at once with an empty
/// 200, so Claude never waits; answering permissions from the pad comes with #54. Events go to the UI thread.
/// </summary>
internal sealed class HookServer : IDisposable
{
    static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);
    readonly TcpListener listener;
    readonly string token;
    readonly int port;
    readonly Action<Action> post;
    readonly CancellationTokenSource stop = new();

    /// <summary>A checked event, raised on the UI thread.</summary>
    public event Action<HookEvent>? Received;

    public HookServer(int port, string token, Action<Action> post)
    {
        this.port = port;
        this.token = token;
        this.post = post;
        listener = new TcpListener(IPAddress.Loopback, port);
        listener.Server.ExclusiveAddressUse = true;
    }

    public int Port => port;

    /// <summary>Start listening. Returns null, or the problem (for example, another program uses the port).</summary>
    public string? Start()
    {
        try
        {
            listener.Start();
        }
        catch (SocketException e)
        {
            Log.Write("hooks", ("port", port), ("result", "listen-failed"), ("error", e.SocketErrorCode));
            return e.SocketErrorCode == SocketError.AddressAlreadyInUse
                ? $"ポート {port} はほかのプログラムが使っているので、Claude の知らせを受け取れません。設定の「options」の「hooksPort」で変えられます"
                : $"Claude の知らせの受け口を開けませんでした（{e.SocketErrorCode}）";
        }
        Log.Write("hooks", ("port", port), ("result", "listening"));
        _ = AcceptLoop();
        return null;
    }

    async Task AcceptLoop()
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(stop.Token);
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }
            _ = Serve(client);
        }
    }

    async Task Serve(TcpClient client)
    {
        using (client)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            timeout.CancelAfter(ReadTimeout);
            NetworkStream stream = client.GetStream();
            try
            {
                (HttpHead? head, byte[] rest) = await ReadHead(stream, timeout.Token);
                if (head is null)
                {
                    await Answer(stream, 400, "head", null, timeout.Token);
                    return;
                }
                HookCheck? refused = HookProtocol.CheckHead(head, token, port);
                if (refused is not null)
                {
                    await Answer(stream, refused.Status, refused.Reason, head, timeout.Token);
                    return;
                }
                byte[] body = await ReadBody(stream, rest, (int)head.ContentLength, timeout.Token);
                HookCheck checkedBody = HookProtocol.ReadBody(head, body);
                Array.Clear(body); // the body can hold prompts and commands: drop it now
                await Answer(stream, checkedBody.Status, checkedBody.Reason, head, timeout.Token);
                if (checkedBody.Event is { } e) post(() => Received?.Invoke(e));
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
            {
                // The caller went away or was too slow: nothing to answer.
            }
        }
    }

    static async Task Answer(NetworkStream stream, int status, string reason, HttpHead? head, CancellationToken ct)
    {
        string? name = head?.Path.StartsWith(HookProtocol.PathPrefix, StringComparison.Ordinal) == true ? head.Path[HookProtocol.PathPrefix.Length..] : null;
        // Only the event name and the reason: never the body, the headers or the token (D-015).
        if (status != 200) Log.Write("hook-refused", ("event", name), ("status", status), ("reason", reason));
        await stream.WriteAsync(HookProtocol.EmptyResponse(status), ct);
    }

    /// <summary>Read up to the blank line after the headers. Returns the head and the bytes read after it.</summary>
    static async Task<(HttpHead?, byte[])> ReadHead(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[HttpHead.MaxHeadBytes];
        int filled = 0;
        while (filled < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(filled), ct);
            if (n == 0) return (null, []);
            filled += n;
            int end = IndexOfBlankLine(buffer, filled);
            if (end >= 0)
            {
                HttpHead? head = HttpHead.Parse(Encoding.ASCII.GetString(buffer, 0, end));
                return (head, buffer[(end + 4)..filled]);
            }
        }
        return (null, []);
    }

    static int IndexOfBlankLine(byte[] b, int length)
    {
        for (int i = 0; i + 3 < length; i++)
            if (b[i] == '\r' && b[i + 1] == '\n' && b[i + 2] == '\r' && b[i + 3] == '\n') return i;
        return -1;
    }

    static async Task<byte[]> ReadBody(NetworkStream stream, byte[] start, int length, CancellationToken ct)
    {
        var body = new byte[length];
        int filled = Math.Min(start.Length, length);
        Array.Copy(start, body, filled);
        while (filled < length)
        {
            int n = await stream.ReadAsync(body.AsMemory(filled), ct);
            if (n == 0) throw new IOException("The body ended early.");
            filled += n;
        }
        return body;
    }

    public void Dispose()
    {
        stop.Cancel();
        listener.Stop();
        stop.Dispose();
    }
}
