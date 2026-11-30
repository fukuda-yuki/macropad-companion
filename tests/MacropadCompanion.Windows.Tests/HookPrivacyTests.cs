using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MacropadCompanion.Core.Status;
using MacropadCompanion.Hooks;

namespace MacropadCompanion.Windows.Tests;

/// <summary>
/// Requirement 06, chapter 2.3 (#103): a mark put into the prompt, the tool input and the answer of a hook request
/// must not reach the log or the event the app keeps. Only the first 40 characters of a command are kept, for the
/// approval question, so the mark is put after them.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class HookPrivacyTests
{
    const string Token = "test-token-0123456789abcdef0123456789";
    const string Mark = "ZZ-SECRET-MARK-7f3a";
    string folder = "";

    [TestInitialize]
    public void Init()
    {
        folder = Path.Combine(Path.GetTempPath(), "macropad-companion-test-" + Guid.NewGuid().ToString("N"));
        Logging.Log.UseFolder(folder);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    static void Send(int port, string eventName, string body)
    {
        int length = Encoding.UTF8.GetByteCount(body);
        string request = $"POST /macropad-companion/v1/{eventName} HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nContent-Type: application/json\r\n" +
                         $"X-Macropad-Companion-Token: {Token}\r\nContent-Length: {length}\r\n\r\n{body}";
        using var client = new TcpClient();
        client.Connect(IPAddress.Loopback, port);
        NetworkStream stream = client.GetStream();
        stream.Write(Encoding.UTF8.GetBytes(request));
        using var reader = new StreamReader(stream, Encoding.ASCII);
        _ = reader.ReadLine();
    }

    [TestMethod]
    public void TheMarkReachesNeitherTheLogNorTheEvent()
    {
        int port = FreePort();
        var got = new ConcurrentQueue<HookEvent>();
        using (var server = new HookServer(port, Token, a => a()))
        {
            server.Received += (e, wait) => { got.Enqueue(e); wait?.Answer.TrySetResult(""); };
            Assert.IsNull(server.Start());

            string command = new string('x', 50) + Mark;
            Send(port, "UserPromptSubmit", $$$"""{"session_id":"s1","cwd":"C:\\work\\app","prompt":"please {{{Mark}}}"}""");
            Send(port, "PermissionRequest", $$$"""{"session_id":"s1","cwd":"C:\\work\\app","tool_name":"Bash","tool_input":{"command":"{{{command}}}","description":"{{{Mark}}}"}}""");
            Send(port, "PreToolUse", $$$"""{"session_id":"s1","cwd":"C:\\work\\app","tool_name":"Write","tool_input":{"file_path":"C:\\a.txt","content":"{{{Mark}}}"}}""");
            Send(port, "Stop", $$$"""{"session_id":"s1","cwd":"C:\\work\\app","last_assistant_message":"done {{{Mark}}}"}""");
            Send(port, "Notification", $$$"""{"session_id":"s1","cwd":"C:\\work\\app","message":"{{{Mark}}}","notification_type":"idle_prompt"}""");

            var sw = Stopwatch.StartNew();
            while (got.Count < 5 && sw.ElapsedMilliseconds < 3000) Thread.Sleep(20);
        }

        Assert.IsGreaterThanOrEqualTo(4, got.Count, "the events did not arrive");
        foreach (HookEvent e in got)
            Assert.DoesNotContain(Mark, e.ToString(), $"the event {e.EventName} keeps the mark");

        string logs = Directory.Exists(folder)
            ? string.Concat(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(File.ReadAllText))
            : "";
        Assert.DoesNotContain(Mark, logs, "the log has the mark");
    }
}
