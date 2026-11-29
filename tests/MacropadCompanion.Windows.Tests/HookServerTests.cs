using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MacropadCompanion.Core.Status;
using MacropadCompanion.Hooks;

namespace MacropadCompanion.Windows.Tests;

/// <summary>Sends hook requests to the receiver over 127.0.0.1, as Claude Code does (requirement 06, chapter 2.2).</summary>
[TestClass]
[DoNotParallelize]
public sealed class HookServerTests
{
    const string Token = "test-token-0123456789abcdef0123456789";

    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    static string Send(int port, string request)
    {
        using var client = new TcpClient();
        client.Connect(IPAddress.Loopback, port);
        NetworkStream stream = client.GetStream();
        byte[] bytes = Encoding.UTF8.GetBytes(request);
        stream.Write(bytes);
        using var reader = new StreamReader(stream, Encoding.ASCII);
        return reader.ReadLine() ?? "";
    }

    static string Request(int port, string eventName, string body, string token = Token, string? extra = null)
    {
        int length = Encoding.UTF8.GetByteCount(body);
        return $"POST /macropad-companion/v1/{eventName} HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nContent-Type: application/json\r\n" +
               $"X-Macropad-Companion-Token: {token}\r\n{extra}Content-Length: {length}\r\n\r\n{body}";
    }

    static void Until(Func<bool> done)
    {
        var sw = Stopwatch.StartNew();
        while (!done() && sw.ElapsedMilliseconds < 3000) Thread.Sleep(20);
    }

    [TestMethod]
    public void TakesAnEventAndAnswersAtOnce()
    {
        int port = FreePort();
        var got = new ConcurrentQueue<HookEvent>();
        using var server = new HookServer(port, Token, a => a());
        server.Received += got.Enqueue;
        Assert.IsNull(server.Start());

        string body = """{"hook_event_name":"PermissionRequest","session_id":"s1","cwd":"C:\\work\\app","tool_name":"Bash","tool_input":{"command":"npm test"}}""";
        Assert.AreEqual("HTTP/1.1 200 OK", Send(port, Request(port, "PermissionRequest", body)));
        Until(() => !got.IsEmpty);
        Assert.IsTrue(got.TryDequeue(out HookEvent? e));
        Assert.AreEqual("PermissionRequest", e.EventName);
        Assert.AreEqual("Bash", e.ToolName);
        Assert.AreEqual("npm test", e.Preview);
    }

    [TestMethod]
    public void RefusesWrongRequestsAndRaisesNothing()
    {
        int port = FreePort();
        var got = new ConcurrentQueue<HookEvent>();
        using var server = new HookServer(port, Token, a => a());
        server.Received += got.Enqueue;
        Assert.IsNull(server.Start());
        const string body = """{"session_id":"s1"}""";

        Assert.AreEqual("HTTP/1.1 403 Forbidden", Send(port, Request(port, "Stop", body, token: "wrong")));
        Assert.AreEqual("HTTP/1.1 403 Forbidden", Send(port, Request(port, "Stop", body, extra: "Origin: http://example.com\r\n")));
        Assert.AreEqual("HTTP/1.1 403 Forbidden", Send(port, Request(port, "Stop", body).Replace($"Host: 127.0.0.1:{port}", $"Host: localhost:{port}")));
        Assert.AreEqual("HTTP/1.1 415 Unsupported Media Type", Send(port, Request(port, "Stop", body).Replace("application/json", "text/plain")));
        Assert.AreEqual("HTTP/1.1 404 Not Found", Send(port, Request(port, "Other", body)));
        Assert.AreEqual("HTTP/1.1 400 Bad Request", Send(port, "not http\r\n\r\n"));
        Thread.Sleep(200);
        Assert.IsTrue(got.IsEmpty);
    }

    [TestMethod]
    public void SaysWhenThePortIsTaken()
    {
        int port = FreePort();
        var other = new TcpListener(IPAddress.Loopback, port);
        other.Start();
        try
        {
            using var server = new HookServer(port, Token, a => a());
            string? problem = server.Start();
            Assert.IsNotNull(problem);
            StringAssert.Contains(problem, port.ToString());
        }
        finally
        {
            other.Stop();
        }
    }
}
