using System.Text;
using MacropadCompanion.Core.Status;

namespace MacropadCompanion.Core.Tests;

/// <summary>Requirement 06, chapter 2.2: requests without the token, or with a wrong Host, type or Origin, are refused.</summary>
[TestClass]
public sealed class HookProtocolTests
{
    const string Token = "0123456789abcdef";
    const int Port = 47613;

    static HttpHead Head(string path = "/macropad-companion/v1/PermissionRequest", string method = "POST", string? host = "127.0.0.1:47613",
        string? type = "application/json", string? token = Token, string? origin = null, string? length = "10")
    {
        var lines = new List<string> { $"{method} {path} HTTP/1.1" };
        if (host is not null) lines.Add($"Host: {host}");
        if (type is not null) lines.Add($"Content-Type: {type}");
        if (token is not null) lines.Add($"X-Macropad-Companion-Token: {token}");
        if (origin is not null) lines.Add($"Origin: {origin}");
        if (length is not null) lines.Add($"Content-Length: {length}");
        return HttpHead.Parse(string.Join("\r\n", lines))!;
    }

    [TestMethod]
    public void AGoodHeadPasses() => Assert.IsNull(HookProtocol.CheckHead(Head(), Token, Port));

    [TestMethod]
    [DataRow("token", null, DisplayName = "no token")]
    [DataRow("token", "wrong", DisplayName = "wrong token")]
    public void TheTokenMustMatch(string reason, string? token) =>
        Assert.AreEqual(reason, HookProtocol.CheckHead(Head(token: token), Token, Port)!.Reason);

    [TestMethod]
    public void OtherRequestsAreRefused()
    {
        Assert.AreEqual("host", HookProtocol.CheckHead(Head(host: "localhost:47613"), Token, Port)!.Reason);
        Assert.AreEqual("host", HookProtocol.CheckHead(Head(host: "evil.example:47613"), Token, Port)!.Reason);
        Assert.AreEqual("host", HookProtocol.CheckHead(Head(host: null), Token, Port)!.Reason);
        Assert.AreEqual("content-type", HookProtocol.CheckHead(Head(type: "text/plain"), Token, Port)!.Reason);
        Assert.AreEqual("origin", HookProtocol.CheckHead(Head(origin: "http://127.0.0.1:47613"), Token, Port)!.Reason);
        Assert.AreEqual("path", HookProtocol.CheckHead(Head(path: "/other"), Token, Port)!.Reason);
        Assert.AreEqual("path", HookProtocol.CheckHead(Head(path: "/macropad-companion/v1/Unknown"), Token, Port)!.Reason);
        Assert.AreEqual("method", HookProtocol.CheckHead(Head(method: "GET"), Token, Port)!.Reason);
        Assert.AreEqual("length", HookProtocol.CheckHead(Head(length: null), Token, Port)!.Reason);
        Assert.AreEqual(413, HookProtocol.CheckHead(Head(length: "2000000"), Token, Port)!.Status);
        Assert.IsNull(HookProtocol.CheckHead(Head(type: "application/json; charset=utf-8"), Token, Port));
    }

    [TestMethod]
    public void AHeaderGivenTwiceIsNotARequest() =>
        Assert.IsNull(HttpHead.Parse("POST /x HTTP/1.1\r\nHost: a\r\nhost: b"));

    [TestMethod]
    public void TheBodyKeepsOnlyNames()
    {
        string json = """
            { "hook_event_name": "PermissionRequest", "session_id": "abc", "cwd": "C:\\work\\app",
              "tool_name": "Bash", "tool_input": { "command": "npm test\n&& echo secret-prompt-text" },
              "prompt": "secret-prompt-text", "transcript_path": "C:\\x.jsonl" }
            """;
        HookCheck c = HookProtocol.ReadBody(Head(), Encoding.UTF8.GetBytes(json));
        Assert.AreEqual(200, c.Status, c.Reason);
        HookEvent e = c.Event!;
        Assert.AreEqual("PermissionRequest", e.EventName);
        Assert.AreEqual("abc", e.SessionId);
        Assert.AreEqual(@"C:\work\app", e.Cwd);
        Assert.AreEqual("Bash", e.ToolName);
        Assert.AreEqual("npm test && echo secret-prompt-text", e.Preview);
        // Nothing else of the body is kept.
        Assert.DoesNotContain("transcript", e.ToString());
    }

    static SessionGrant? GrantOf(string suggestions, string path = "/macropad-companion/v1/PermissionRequest")
    {
        string json = $$"""{ "session_id": "abc", "tool_name": "Bash", "permission_suggestions": {{suggestions}} }""";
        return HookProtocol.ReadBody(Head(path), Encoding.UTF8.GetBytes(json)).Event!.Grant;
    }

    [TestMethod]
    public void ASuggestedAllowRuleIsKeptForTheSessionOnly()
    {
        SessionGrant g = GrantOf("""
            [ { "type": "addRules", "rules": [ { "toolName": "Bash", "ruleContent": "npm test:*" }, { "toolName": "mcp__x__y" } ],
                "behavior": "allow", "destination": "localSettings", "extra": "dropped" } ]
            """)!;
        Assert.AreEqual(
            """[{"type":"addRules","rules":[{"toolName":"Bash","ruleContent":"npm test:*"},{"toolName":"mcp__x__y"}],"behavior":"allow","destination":"session"}]""",
            g.Json);
        Assert.AreEqual("Bash(npm test:*)、mcp__x__y", g.Summary);
        Assert.AreEqual("addRules", g.Types);
    }

    [TestMethod]
    public void OnlySafeSuggestionsAreKept()
    {
        SessionGrant g = GrantOf("""
            [ { "type": "setMode", "mode": "bypassPermissions", "destination": "session" },
              { "type": "setMode", "mode": "acceptEdits", "destination": "userSettings" },
              { "type": "addRules", "rules": [ { "toolName": "Bash" } ], "behavior": "deny", "destination": "session" },
              { "type": "replaceRules", "rules": [ { "toolName": "Bash" } ], "behavior": "allow", "destination": "session" },
              { "type": "removeRules", "rules": [ { "toolName": "Bash" } ], "behavior": "deny", "destination": "session" },
              { "type": "addDirectories", "directories": [ "C:\\work\\other" ], "destination": "projectSettings" },
              { "type": "removeDirectories", "directories": [ "C:\\work" ], "destination": "session" },
              "text", 5 ]
            """)!;
        Assert.AreEqual(
            """[{"type":"setMode","mode":"acceptEdits","destination":"session"},{"type":"addDirectories","directories":["C:\\work\\other"],"destination":"session"}]""",
            g.Json);
        Assert.AreEqual("setMode,addDirectories", g.Types);
        Assert.DoesNotContain("work", g.Summary);
    }

    [TestMethod]
    public void WithoutUsableSuggestionsThereIsNoGrant()
    {
        Assert.IsNull(GrantOf("[]"));
        Assert.IsNull(GrantOf("\"addRules\""));
        Assert.IsNull(GrantOf("""[ { "type": "setMode", "mode": "dontAsk", "destination": "session" } ]"""));
        Assert.IsNull(GrantOf("""[ { "type": "addRules", "rules": [], "behavior": "allow", "destination": "session" } ]"""));
        // Only a permission request carries one.
        Assert.IsNull(GrantOf("""[ { "type": "setMode", "mode": "acceptEdits", "destination": "session" } ]""", "/macropad-companion/v1/PreToolUse"));
    }

    [TestMethod]
    public void ALongRuleIsCutInTheOverlayButNotInTheAnswer()
    {
        string content = new('x', 100);
        SessionGrant g = GrantOf($$"""[ { "type": "addRules", "rules": [ { "toolName": "Bash", "ruleContent": "{{content}}" } ], "behavior": "allow", "destination": "session" } ]""")!;
        Assert.AreEqual(41, g.Summary.Length);
        StringAssert.Contains(g.Json, content);
    }

    [TestMethod]
    public void APreviewIsShortAndOnlyForPermissions()
    {
        string json = $$"""{ "session_id": "a", "tool_name": "Bash", "tool_input": { "command": "{{new string('x', 200)}}" } }""";
        Assert.AreEqual(41, HookProtocol.ReadBody(Head(), Encoding.UTF8.GetBytes(json)).Event!.Preview!.Length);
        Assert.IsNull(HookProtocol.ReadBody(Head("/macropad-companion/v1/PreToolUse"), Encoding.UTF8.GetBytes(json)).Event!.Preview);
    }

    [TestMethod]
    public void BadBodiesAreRefused()
    {
        Assert.AreEqual("json", HookProtocol.ReadBody(Head(), "{"u8).Reason);
        Assert.AreEqual("not-object", HookProtocol.ReadBody(Head(), "[]"u8).Reason);
        Assert.AreEqual("no-session", HookProtocol.ReadBody(Head(), "{}"u8).Reason);
        Assert.AreEqual("event-mismatch", HookProtocol.ReadBody(Head(), """{"hook_event_name":"Stop","session_id":"a"}"""u8).Reason);
    }

    [TestMethod]
    public void TokensAreNewAndLong()
    {
        string a = HookProtocol.NewToken(), b = HookProtocol.NewToken();
        Assert.AreEqual(64, a.Length);
        Assert.AreNotEqual(a, b);
    }

    [TestMethod]
    public void TheEmptyAnswerIsAValidResponse() =>
        Assert.AreEqual("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", Encoding.ASCII.GetString(HookProtocol.EmptyResponse()));

    [TestMethod]
    [DataRow("Edit", """{"file_path":"C:\\Users\\me\\app\\Program.cs"}""", "Program.cs")]
    [DataRow("Write", """{"file_path":"/home/me/app/a.txt"}""", "a.txt")]
    [DataRow("WebFetch", """{"url":"https://learn.microsoft.com/dotnet/?q=secret"}""", "learn.microsoft.com")]
    [DataRow("mcp__docs__search", """{"query":"secret"}""", null)]
    public void ThePreviewShowsLittle(string tool, string input, string? expected)
    {
        string json = $$"""{ "session_id": "a", "tool_name": "{{tool}}", "tool_input": {{input}} }""";
        Assert.AreEqual(expected, HookProtocol.ReadBody(Head(), Encoding.UTF8.GetBytes(json)).Event!.Preview);
    }
}
