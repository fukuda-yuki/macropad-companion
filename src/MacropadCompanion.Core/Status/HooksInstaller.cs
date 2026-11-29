using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MacropadCompanion.Core.Status;

/// <summary>
/// Adds the app's hooks to the text of Claude Code's settings.json, or takes them out (research 05, chapter 4.3;
/// requirement 07, chapter 4.3). Other hooks and settings stay as they are. The app's own hooks are known by
/// the path "/macropad-companion/" in their URL. Only text in and text out: the caller reads and writes the file.
/// </summary>
public static class HooksInstaller
{
    const string Marker = "/macropad-companion/";

    /// <summary>The new text with the app's hooks, or an error when the text is not a JSON object.</summary>
    public static (string? Text, string? Error) Install(string? current, int port, string token)
    {
        (JsonObject? root, string? error) = Parse(current);
        if (root is null) return (null, error);
        Remove(root);
        if (root["hooks"] is not JsonObject hooks)
        {
            if (root["hooks"] is not null) return (null, "settings.json の「hooks」がオブジェクトではないので、触りませんでした。");
            hooks = [];
            root["hooks"] = hooks;
        }
        foreach (string name in HookProtocol.Events)
        {
            if (hooks[name] is not JsonArray list)
            {
                if (hooks[name] is not null) return (null, $"settings.json の「hooks」の「{name}」が並びではないので、触りませんでした。");
                list = [];
                hooks[name] = list;
            }
            list.Add(new JsonObject
            {
                ["hooks"] = new JsonArray(new JsonObject
                {
                    ["type"] = "http",
                    ["url"] = $"http://127.0.0.1:{port}{HookProtocol.PathPrefix}{name}",
                    // A permission waits for the pad (#54); the others must never hold Claude up.
                    ["timeout"] = name == "PermissionRequest" ? 600 : 3,
                    ["headers"] = new JsonObject { [HookProtocol.TokenHeader] = token },
                }),
            });
        }
        return (Write(root), null);
    }

    /// <summary>The text without the app's hooks. Groups and events left empty are removed too.</summary>
    public static (string? Text, string? Error) Uninstall(string? current)
    {
        (JsonObject? root, string? error) = Parse(current);
        if (root is null) return (null, error);
        Remove(root);
        return (Write(root), null);
    }

    /// <summary>True when the text has the app's hooks.</summary>
    public static bool IsInstalled(string? current) => current is not null && current.Contains(Marker, StringComparison.Ordinal);

    static (JsonObject?, string?) Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return ([], null);
        try
        {
            return JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) is JsonObject o
                ? (o, null)
                : (null, "settings.json がオブジェクト（{ }）ではないので、触りませんでした。");
        }
        catch (JsonException e)
        {
            return (null, $"settings.json の {e.LineNumber + 1} 行目が読めないので、触りませんでした。");
        }
    }

    static void Remove(JsonObject root)
    {
        if (root["hooks"] is not JsonObject hooks) return;
        foreach (string name in hooks.Select(kv => kv.Key).ToList())
        {
            if (hooks[name] is not JsonArray groups) continue;
            foreach (JsonNode? group in groups.ToList())
            {
                if (group?["hooks"] is not JsonArray list) continue;
                foreach (JsonNode? h in list.Where(IsOurs).ToList()) list.Remove(h);
                if (list.Count == 0) groups.Remove(group);
            }
            if (groups.Count == 0) hooks.Remove(name);
        }
        if (hooks.Count == 0) root.Remove("hooks");
    }

    static bool IsOurs(JsonNode? hook) =>
        hook?["url"] is JsonValue v && v.TryGetValue(out string? url) && url.Contains(Marker, StringComparison.Ordinal);

    static string Write(JsonObject root) =>
        root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";
}
