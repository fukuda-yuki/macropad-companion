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
        server.Received += (e, wait) => { got.Enqueue(e); wait?.Answer.TrySetResult(""); };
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
        server.Received += (e, _) => got.Enqueue(e);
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

    static string SendAll(TcpClient client, string request)
    {
        NetworkStream stream = client.GetStream();
        stream.Write(Encoding.UTF8.GetBytes(request));
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    [TestMethod]
    public void APermissionWaitsForThePadAndGetsTheAnswer()
    {
        int port = FreePort();
        HookServer.PermissionWait? held = null;
        using var server = new HookServer(port, Token, a => a());
        server.Received += (_, wait) => held = wait;
        Assert.IsNull(server.Start());

        using var client = new TcpClient();
        client.Connect(IPAddress.Loopback, port);
        Task<string> response = Task.Run(() => SendAll(client, Request(port, "PermissionRequest", """{"session_id":"s1","tool_name":"Bash"}""")));
        Until(() => held is not null);
        Assert.IsNotNull(held);
        Thread.Sleep(300);
        Assert.IsFalse(response.IsCompleted, "the request must stay open until the pad answers");

        held.Answer.TrySetResult(Approvals.ResponseJson(ApproveDecision.AllowOnce));
        Assert.IsTrue(response.Wait(3000));
        StringAssert.StartsWith(response.Result, "HTTP/1.1 200 OK");
        StringAssert.Contains(response.Result, "\"behavior\":\"allow\"");
    }

    [TestMethod]
    public void APermissionClosedByClaudeIsGone()
    {
        int port = FreePort();
        HookServer.PermissionWait? held = null;
        bool gone = false;
        using var server = new HookServer(port, Token, a => a());
        server.Received += (_, wait) => { held = wait; wait!.Gone = () => gone = true; };
        Assert.IsNull(server.Start());

        using (var client = new TcpClient())
        {
            client.Connect(IPAddress.Loopback, port);
            client.GetStream().Write(Encoding.UTF8.GetBytes(Request(port, "PermissionRequest", """{"session_id":"s1","tool_name":"Bash"}""")));
            Until(() => held is not null);
        }
        Until(() => gone);
        Assert.IsTrue(gone);
    }
}
