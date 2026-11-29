using System.Net;
using System.Net.Sockets;
using System.Text;
using MacropadCompanion.Core.Status;
using MacropadCompanion.Logging;

namespace MacropadCompanion.Hooks;

/// <summary>
/// Takes the HTTP hooks of Claude Code on 127.0.0.1 only (design 01, chapter 6; D-030). Reads the request line,
/// the headers and a body of the stated length, and nothing more. Every event is answered at once with an empty
/// 200, so Claude never waits, except a PermissionRequest that the pad can answer: that request stays open until
/// the answer comes (requirement 05, chapter 4.4). Events go to the UI thread.
/// </summary>
internal sealed class HookServer : IDisposable
{
    /// <summary>A permission request that waits. Set <see cref="Answer"/> to "" (no decision) or to the answer JSON.</summary>
    public sealed class PermissionWait
    {
        public TaskCompletionSource<string> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Raised on the UI thread when the request closed or timed out without an answer.</summary>
        public Action? Gone { get; set; }
    }

    /// <summary>Just under the 600 seconds of the hook, so the request ends with "no decision", never with an error.</summary>
    internal static TimeSpan PermissionWaitLimit { get; set; } = TimeSpan.FromSeconds(590);

    static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);
    readonly TcpListener listener;
    readonly string token;
    readonly int port;
    readonly Action<Action> post;
    readonly CancellationTokenSource stop = new();

    /// <summary>A checked event, raised on the UI thread. A PermissionRequest comes with a wait that must be answered.</summary>
    public event Action<HookEvent, PermissionWait?>? Received;

    /// <summary>A request was refused; raised on the UI thread with the reason (for example "token").</summary>
    public event Action<string>? Refused;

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
                if (checkedBody.Event is { EventName: "PermissionRequest" } p)
                {
                    await WaitForAnswer(stream, p);
                    return;
                }
                await Answer(stream, checkedBody.Status, checkedBody.Reason, head, timeout.Token);
                if (checkedBody.Event is { } e) post(() => Received?.Invoke(e, null));
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
            {
                // The caller went away or was too slow: nothing to answer.
            }
        }
    }

    /// <summary>Keep the request open until the pad answers, the caller goes away, or the time runs out.</summary>
    async Task WaitForAnswer(NetworkStream stream, HookEvent e)
    {
        var wait = new PermissionWait();
        post(() =>
        {
            if (Received is null) wait.Answer.TrySetResult("");
            else Received.Invoke(e, wait);
        });
        // A read returns 0 when Claude closes the request, for example after an answer on the screen.
        var closed = stream.ReadAsync(new byte[1], stop.Token).AsTask();
        var limit = Task.Delay(PermissionWaitLimit, stop.Token);
        Task first = await Task.WhenAny(wait.Answer.Task, closed, limit);
        if (first != wait.Answer.Task)
        {
            wait.Answer.TrySetResult("");
            post(() => wait.Gone?.Invoke());
            if (first == closed) return;
        }
        string json = await wait.Answer.Task;
        // Only that an answer was sent: the answer and the tool stay out of the log (D-015).
        Log.Write("hook-permission", ("result", json.Length == 0 ? "no-decision" : "answered"));
        using var write = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        write.CancelAfter(ReadTimeout);
        await stream.WriteAsync(HookProtocol.JsonResponse(json), write.Token);
    }

    async Task Answer(NetworkStream stream, int status, string reason, HttpHead? head, CancellationToken ct)
    {
        if (status != 200) post(() => Refused?.Invoke(reason));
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
