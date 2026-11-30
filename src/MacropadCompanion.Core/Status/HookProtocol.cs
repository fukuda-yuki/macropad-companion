using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MacropadCompanion.Core.Status;

/// <summary>The head of an HTTP/1.1 request: method, path and headers (names in any case).</summary>
public sealed record HttpHead(string Method, string Path, IReadOnlyDictionary<string, string> Headers)
{
    public const int MaxHeadBytes = 16 * 1024;

    public string? Header(string name) => Headers.TryGetValue(name, out string? v) ? v : null;

    /// <summary>The length of the body, or -1 when it is missing or wrong.</summary>
    public long ContentLength => long.TryParse(Header("Content-Length"), out long n) && n >= 0 ? n : -1;

    /// <summary>Read the head (without the blank line at its end). Null when it is not an HTTP/1.x request.</summary>
    public static HttpHead? Parse(string text)
    {
        string[] lines = text.Split("\r\n");
        string[] first = lines[0].Split(' ');
        if (first.Length != 3 || !first[2].StartsWith("HTTP/1.", StringComparison.Ordinal)) return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines.Skip(1))
        {
            if (line.Length == 0) continue;
            int colon = line.IndexOf(':');
            if (colon <= 0) return null;
            string name = line[..colon].Trim();
            // A header given twice is refused: it could be used to slip a second value past the checks.
            if (headers.ContainsKey(name)) return null;
            headers[name] = line[(colon + 1)..].Trim();
        }
        return new HttpHead(first[0], first[1], headers);
    }
}

/// <summary>The result of checking a request: the event, or the HTTP status and the reason to log.</summary>
public sealed record HookCheck(HookEvent? Event, int Status, string Reason);

/// <summary>
/// Checks the requests of the hooks and keeps only the names the app uses (design 01, chapter 6;
/// requirement 06, chapter 2.2; research 05, chapter 4.2). No Windows calls, so all checks are tested on Linux.
/// </summary>
public static class HookProtocol
{
    public const string PathPrefix = "/macropad-companion/v1/";
    public const string TokenHeader = "X-Macropad-Companion-Token";
    public const int MaxBodyBytes = 1024 * 1024;
    const int CommandPreviewLength = 40;

    /// <summary>The events the app takes (research 05, chapter 4.3).</summary>
    public static readonly IReadOnlyList<string> Events =
    [
        "UserPromptSubmit", "PreToolUse", "PermissionRequest", "PostToolUse", "PostToolUseFailure",
        "Notification", "Stop", "StopFailure", "SessionEnd",
    ];

    /// <summary>A new token: 32 random bytes as hexadecimal.</summary>
    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    /// <summary>Check the head before the body is read. Null when it is fine so far.</summary>
    public static HookCheck? CheckHead(HttpHead head, string token, int port)
    {
        if (head.Method != "POST") return Refuse(405, "method");
        if (!head.Path.StartsWith(PathPrefix, StringComparison.Ordinal) || !Events.Contains(head.Path[PathPrefix.Length..]))
            return Refuse(404, "path");
        if (head.Header("Host") != $"127.0.0.1:{port}") return Refuse(403, "host");
        if (head.Header("Origin") is not null) return Refuse(403, "origin");
        string? type = head.Header("Content-Type");
        if (type is null || !type.Split(';')[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase))
            return Refuse(415, "content-type");
        string? given = head.Header(TokenHeader);
        if (given is null || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(token)))
            return Refuse(403, "token");
        long length = head.ContentLength;
        if (length < 0) return Refuse(411, "length");
        if (length > MaxBodyBytes) return Refuse(413, "too-large");
        return null;
    }

    /// <summary>Read the body of a checked request, and keep only the names (the rest is dropped at once).</summary>
    public static HookCheck ReadBody(HttpHead head, ReadOnlySpan<byte> body, string app = "Claude")
    {
        string eventName = head.Path[PathPrefix.Length..];
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body.ToArray());
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Refuse(400, "not-object");
            string? named = Text(root, "hook_event_name");
            if (named is not null && named != eventName) return Refuse(400, "event-mismatch");
            string? session = Text(root, "session_id");
            if (string.IsNullOrEmpty(session)) return Refuse(400, "no-session");
            var e = new HookEvent(app, eventName, session,
                Cwd: Text(root, "cwd"),
                SessionTitle: Text(root, "session_title"),
                ToolName: Text(root, "tool_name"),
                NotificationType: Text(root, "notification_type"),
                ErrorKind: Text(root, "error"))
            {
                Preview = eventName == "PermissionRequest" ? PreviewOf(root) : null,
                Grant = eventName == "PermissionRequest" ? SessionGrant.FromSuggestions(root) : null,
            };
            return new HookCheck(e, 200, "ok");
        }
        catch (JsonException)
        {
            return Refuse(400, "json");
        }
    }

    /// <summary>The empty answer: the event was taken, Claude goes on (research 05, chapter 1.2).</summary>
    public static byte[] EmptyResponse(int status = 200) =>
        Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {Reason(status)}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");

    /// <summary>An answer with a JSON body, or the empty answer when the body is empty.</summary>
    public static byte[] JsonResponse(string json)
    {
        if (json.Length == 0) return EmptyResponse();
        byte[] body = Encoding.UTF8.GetBytes(json);
        byte[] head = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        return [.. head, .. body];
    }

    static string Reason(int status) => status switch
    {
        200 => "OK", 400 => "Bad Request", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed",
        411 => "Length Required", 413 => "Content Too Large", 415 => "Unsupported Media Type", _ => "Error",
    };

    static HookCheck Refuse(int status, string reason) => new(null, status, reason);

    static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>
    /// What the approval overlay shows (requirement 05, chapter 4.3): the first 40 characters of a command,
    /// the file name without folders, or the host of a web address. Never logged or notified.
    /// </summary>
    static string? PreviewOf(JsonElement root)
    {
        if (!root.TryGetProperty("tool_input", out JsonElement input) || input.ValueKind != JsonValueKind.Object) return null;
        string? tool = Text(root, "tool_name");
        switch (tool)
        {
            case "Bash" or "PowerShell":
                string? command = Text(input, "command")?.ReplaceLineEndings(" ").Trim();
                return command is null ? null : command.Length <= CommandPreviewLength ? command : command[..CommandPreviewLength] + "…";
            case "Edit" or "Write" or "MultiEdit" or "NotebookEdit":
                string? file = Text(input, "file_path") ?? Text(input, "notebook_path");
                return file?.Split('\\', '/').LastOrDefault(x => x.Length > 0);
            case "WebFetch":
                return Uri.TryCreate(Text(input, "url"), UriKind.Absolute, out Uri? uri) ? uri.Host : null;
            default:
                return null;
        }
    }
}
