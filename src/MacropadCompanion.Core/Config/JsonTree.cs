using System.Text;
using System.Text.Json;

namespace MacropadCompanion.Core.Config;

/// <summary>The kind of a value in a JSONC document.</summary>
public enum JKind { Object, Array, String, Number, True, False, Null }

/// <summary>
/// One value of a JSONC document, with the line it starts on (1-based).
/// System.Text.Json does not keep line numbers in JsonDocument, so this small tree keeps them,
/// which lets the validator say "line 12: unknown item" (requirement 02, chapter 8).
/// </summary>
public sealed class JNode
{
    public JKind Kind { get; }
    public int Line { get; }
    public string? Text { get; init; }
    public double Number { get; init; }
    public IReadOnlyList<JProperty> Properties { get; init; } = [];
    public IReadOnlyList<JNode> Items { get; init; } = [];

    public JNode(JKind kind, int line) { Kind = kind; Line = line; }

    public JNode? this[string name] => Properties.FirstOrDefault(p => p.Name == name)?.Value;

    public bool IsBool => Kind is JKind.True or JKind.False;

    public string KindName => Kind switch
    {
        JKind.Object => "オブジェクト（{ }）",
        JKind.Array => "並び（[ ]）",
        JKind.String => "文字",
        JKind.Number => "数",
        JKind.True or JKind.False => "true か false",
        _ => "null",
    };
}

/// <summary>A property of an object, with the line of its name.</summary>
public sealed record JProperty(string Name, int Line, JNode Value);

/// <summary>A syntax error with its line (1-based).</summary>
public sealed class JsonSyntaxError(int line, string message) : Exception(message)
{
    public int Line { get; } = line;
}

public static class JsonTree
{
    static readonly JsonReaderOptions Options = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        MaxDepth = 64,
    };

    /// <summary>Parse JSON with comments and trailing commas.</summary>
    /// <exception cref="JsonSyntaxError">The text is not valid JSONC.</exception>
    public static JNode Parse(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        int[] lineStarts = LineStarts(bytes);
        var reader = new Utf8JsonReader(bytes, Options);
        try
        {
            if (!reader.Read())
                throw new JsonSyntaxError(1, "ファイルが空です。");
            JNode root = ReadValue(ref reader, lineStarts);
            if (reader.Read())
                throw new JsonSyntaxError(LineOf(lineStarts, reader.TokenStartIndex), "設定の終わりのあとに、まだ文字があります。");
            return root;
        }
        catch (JsonException ex)
        {
            int line = (int)(ex.LineNumber ?? 0) + 1;
            throw new JsonSyntaxError(line, "書き方の誤りがあります（カッコ、カンマ、引用符の閉じ忘れなど）。");
        }
    }

    static JNode ReadValue(ref Utf8JsonReader reader, int[] lineStarts)
    {
        int line = LineOf(lineStarts, reader.TokenStartIndex);
        switch (reader.TokenType)
        {
            case JsonTokenType.StartObject:
            {
                var props = new List<JProperty>();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    string name = reader.GetString()!;
                    int nameLine = LineOf(lineStarts, reader.TokenStartIndex);
                    if (props.Any(p => p.Name == name))
                        throw new JsonSyntaxError(nameLine, $"「{name}」が 2 回書かれています。");
                    reader.Read();
                    props.Add(new JProperty(name, nameLine, ReadValue(ref reader, lineStarts)));
                }
                return new JNode(JKind.Object, line) { Properties = props };
            }
            case JsonTokenType.StartArray:
            {
                var items = new List<JNode>();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    items.Add(ReadValue(ref reader, lineStarts));
                return new JNode(JKind.Array, line) { Items = items };
            }
            case JsonTokenType.String:
                return new JNode(JKind.String, line) { Text = reader.GetString() };
            case JsonTokenType.Number:
                return new JNode(JKind.Number, line) { Number = reader.GetDouble() };
            case JsonTokenType.True:
                return new JNode(JKind.True, line);
            case JsonTokenType.False:
                return new JNode(JKind.False, line);
            default:
                return new JNode(JKind.Null, line);
        }
    }

    static int[] LineStarts(byte[] bytes)
    {
        var starts = new List<int> { 0 };
        for (int i = 0; i < bytes.Length; i++)
            if (bytes[i] == (byte)'\n') starts.Add(i + 1);
        return [.. starts];
    }

    static int LineOf(int[] lineStarts, long offset)
    {
        int i = Array.BinarySearch(lineStarts, (int)offset);
        return (i >= 0 ? i : ~i - 1) + 1;
    }
}
