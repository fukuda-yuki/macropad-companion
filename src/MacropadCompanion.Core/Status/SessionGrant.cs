using System.Text;
using System.Text.Json;

namespace MacropadCompanion.Core.Status;

/// <summary>
/// What the pad sends for "allow, and do not ask again in this session" (D-044): the permission updates that
/// Claude itself suggested for this request, cut down to what the pad may send.
/// <list type="bullet">
/// <item>Kept: allow rules (addRules with behavior allow), the mode "acceptEdits" (setMode), and added folders (addDirectories).</item>
/// <item>Every entry is written for the session only. A rule in a settings file is never written from the pad.</item>
/// <item>Dropped: deny and ask rules, replaced or removed rules, and every other mode (auto, dontAsk, bypassPermissions, ...).</item>
/// </list>
/// Held in memory until the request is answered. Only <see cref="Types"/> may go to the log (D-015).
/// </summary>
/// <param name="Json">The array for "updatedPermissions".</param>
/// <param name="Summary">A short text for the overlay, such as "Bash(npm test:*)".</param>
/// <param name="Types">The kinds of entries, such as "addRules,setMode", for the log.</param>
public sealed record SessionGrant(string Json, string Summary, string Types)
{
    const int SummaryLength = 40;

    /// <summary>Read "permission_suggestions" of a PermissionRequest. Null when nothing in it may be sent.</summary>
    public static SessionGrant? FromSuggestions(JsonElement root)
    {
        if (!root.TryGetProperty("permission_suggestions", out JsonElement list) || list.ValueKind != JsonValueKind.Array) return null;
        using var buffer = new MemoryStream();
        var words = new List<string>();
        var types = new List<string>();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartArray();
            foreach (JsonElement entry in list.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object) continue;
                switch (Text(entry, "type"))
                {
                    case "addRules" when Text(entry, "behavior") == "allow":
                        List<(string Tool, string? Content)> rules = Rules(entry);
                        if (rules.Count == 0) break;
                        w.WriteStartObject();
                        w.WriteString("type", "addRules");
                        w.WriteStartArray("rules");
                        foreach ((string tool, string? content) in rules)
                        {
                            w.WriteStartObject();
                            w.WriteString("toolName", tool);
                            if (content is not null) w.WriteString("ruleContent", content);
                            w.WriteEndObject();
                            words.Add(content is null ? tool : $"{tool}({content})");
                        }
                        w.WriteEndArray();
                        w.WriteString("behavior", "allow");
                        w.WriteString("destination", "session");
                        w.WriteEndObject();
                        types.Add("addRules");
                        break;
                    case "setMode" when Text(entry, "mode") == "acceptEdits":
                        w.WriteStartObject();
                        w.WriteString("type", "setMode");
                        w.WriteString("mode", "acceptEdits");
                        w.WriteString("destination", "session");
                        w.WriteEndObject();
                        words.Add("ファイルの編集");
                        types.Add("setMode");
                        break;
                    case "addDirectories":
                        List<string> folders = Strings(entry, "directories");
                        if (folders.Count == 0) break;
                        w.WriteStartObject();
                        w.WriteString("type", "addDirectories");
                        w.WriteStartArray("directories");
                        foreach (string f in folders) w.WriteStringValue(f);
                        w.WriteEndArray();
                        w.WriteString("destination", "session");
                        w.WriteEndObject();
                        words.Add($"フォルダー {folders.Count} つ");
                        types.Add("addDirectories");
                        break;
                }
            }
            w.WriteEndArray();
        }
        if (types.Count == 0) return null;
        string summary = string.Join("、", words).ReplaceLineEndings(" ");
        if (summary.Length > SummaryLength) summary = summary[..SummaryLength] + "…";
        return new SessionGrant(Encoding.UTF8.GetString(buffer.ToArray()), summary, string.Join(",", types.Distinct()));
    }

    static List<(string Tool, string? Content)> Rules(JsonElement entry)
    {
        var rules = new List<(string, string?)>();
        if (!entry.TryGetProperty("rules", out JsonElement list) || list.ValueKind != JsonValueKind.Array) return rules;
        foreach (JsonElement r in list.EnumerateArray())
        {
            if (r.ValueKind != JsonValueKind.Object) continue;
            string? tool = Text(r, "toolName");
            if (!string.IsNullOrEmpty(tool)) rules.Add((tool, Text(r, "ruleContent")));
        }
        return rules;
    }

    static List<string> Strings(JsonElement entry, string name)
    {
        var list = new List<string>();
        if (!entry.TryGetProperty(name, out JsonElement items) || items.ValueKind != JsonValueKind.Array) return list;
        foreach (JsonElement i in items.EnumerateArray())
            if (i.ValueKind == JsonValueKind.String && i.GetString() is { Length: > 0 } s) list.Add(s);
        return list;
    }

    static string? Text(JsonElement o, string name) =>
        o.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
