using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MacropadCompanion.Core.Config;

/// <summary>A fixed text: its name in the list, the text, and whether Enter is pressed after it (U12; D-023).</summary>
public sealed record Snippet(string Name, string Text, bool Enter);

/// <summary>
/// app-settings.json: the settings changed in the app's settings window (D-023). Only the snippets for now.
/// The app writes this file; config.jsonc is never written by the app.
/// </summary>
public sealed record AppSettings(IReadOnlyList<Snippet> Snippets)
{
    public const string FileName = "app-settings.json";
    public const int MaxSnippets = 50;
    public const int MaxNameLength = 40;
    public const int MaxTextLength = 4000;

    public static readonly AppSettings Empty = new([]);

    /// <summary>The first snippets, so that the list is not empty on the first start.</summary>
    public static readonly AppSettings Sample = new(
    [
        new Snippet("続けて", "続けて", Enter: true),
        new Snippet("日本語で説明", "日本語で説明して", Enter: true),
        new Snippet("ほかの案も出して", "ほかの案も出して", Enter: true),
    ]);

    /// <summary>
    /// The snippet that a key puts in (D-039, D-040): found by its name in these snippets, else in the first ones,
    /// so that a key added in a newer version works before the owner adds its snippet. The key's "enter" wins
    /// over the snippet's own: the default config sends on a press and only puts the text in on a hold.
    /// </summary>
    public Snippet? Resolve(SnippetAction action)
    {
        Snippet? found = Snippets.FirstOrDefault(s => s.Name == action.Name)
            ?? Sample.Snippets.FirstOrDefault(s => s.Name == action.Name);
        return found is null || action.Enter is not bool enter ? found : found with { Enter = enter };
    }

    /// <summary>Read and check the file. Problems get line numbers, like config.jsonc.</summary>
    public static (AppSettings? Settings, IReadOnlyList<ConfigMessage> Errors) Read(string text)
    {
        var errors = new List<ConfigMessage>();
        void Error(int line, string message) => errors.Add(new ConfigMessage(FileName, line, message));

        JNode root;
        try { root = JsonTree.Parse(text); }
        catch (JsonSyntaxError e) { Error(e.Line, e.Message); return (null, errors); }

        if (root.Kind != JKind.Object) { Error(root.Line, "設定の全体は、オブジェクト（{ }）で書いてください。"); return (null, errors); }
        foreach (JProperty p in root.Properties)
            if (p.Name is not ("version" or "snippets"))
                Error(p.Line, NameSuggester.WithHint($"「{p.Name}」という項目はありません。", p.Name, ["version", "snippets"]));
        if (root["version"] is { } v && (v.Kind != JKind.Number || v.Number != 1)) Error(v.Line, "「version」は 1 にしてください。");

        var snippets = new List<Snippet>();
        JNode? list = root["snippets"];
        if (list is not null && list.Kind != JKind.Array) Error(list.Line, "「snippets」は並び（[ ]）で書いてください。");
        else if (list is not null)
        {
            if (list.Items.Count > MaxSnippets) Error(list.Line, $"決まり文句は {MaxSnippets} 個までです。");
            foreach (JNode s in list.Items)
            {
                if (s.Kind != JKind.Object) { Error(s.Line, "決まり文句は、オブジェクト（{ }）で書いてください。"); continue; }
                foreach (JProperty p in s.Properties)
                    if (p.Name is not ("name" or "text" or "enter"))
                        Error(p.Line, NameSuggester.WithHint($"決まり文句に「{p.Name}」という項目はありません。", p.Name, ["name", "text", "enter"]));
                string? name = s["name"] is { Kind: JKind.String } n ? n.Text : null;
                string? body = s["text"] is { Kind: JKind.String } t ? t.Text : null;
                JNode? enter = s["enter"];
                if (string.IsNullOrWhiteSpace(name) || name.Length > MaxNameLength)
                    Error(s.Line, $"決まり文句の「name」は、1〜{MaxNameLength} 文字の文字にしてください。");
                if (string.IsNullOrEmpty(body) || body.Length > MaxTextLength)
                    Error(s.Line, $"決まり文句の「text」は、1〜{MaxTextLength} 文字の文字にしてください。");
                if (enter is not null && !enter.IsBool) Error(enter.Line, "「enter」は true か false にしてください。");
                if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrEmpty(body))
                    snippets.Add(new Snippet(name!, body!, enter?.Kind == JKind.True));
            }
        }
        return errors.Count > 0 ? (null, errors) : (new AppSettings(snippets), errors);
    }

    /// <summary>The text of the file. Japanese stays readable (not escaped).</summary>
    public string ToJson()
    {
        var root = new JsonObject
        {
            ["version"] = 1,
            ["snippets"] = new JsonArray([.. Snippets.Select(s => (JsonNode)new JsonObject { ["name"] = s.Name, ["text"] = s.Text, ["enter"] = s.Enter })]),
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";
    }
}

/// <summary>The snippets action: which inputs move the choice and choose while the list is open.</summary>
public sealed record SnippetsAction(string Prev, string Next, string Choose);

/// <summary>
/// The snippet action: one key puts one snippet in, named as in app-settings.json (D-039).
/// The text stays editable in the settings window; the key finds it by its name.
/// <paramref name="Enter"/>: whether to press Enter after it; null keeps the snippet's own setting (D-040).
/// </summary>
public sealed record SnippetAction(string Name, bool? Enter = null);
