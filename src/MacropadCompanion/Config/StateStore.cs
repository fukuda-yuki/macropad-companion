using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MacropadCompanion.Config;

/// <summary>
/// state.json: what the app remembers between runs, now the reasoning level of each profile
/// (requirement 04, chapter 3.1; design 01, chapter 9). No prompts or other text from the apps.
/// Written at most once a second, through a temporary file and a rename. Use it on the UI thread.
/// </summary>
internal sealed class StateStore : IDisposable
{
    public const string FileName = "state.json";
    readonly string path;
    readonly System.Windows.Forms.Timer saveTimer = new() { Interval = 1000 };
    Dictionary<string, string> effort = [];

    public StateStore(string folder)
    {
        path = Path.Combine(folder, FileName);
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Save(); };
    }

    /// <summary>The remembered level of each profile.</summary>
    public IReadOnlyDictionary<string, string> Effort => effort;

    public void Load()
    {
        try
        {
            if (!File.Exists(path)) return;
            JsonObject? root = JsonNode.Parse(File.ReadAllText(path))?.AsObject();
            if (root?["effort"] is JsonObject e)
                effort = e.Where(kv => kv.Value is JsonValue).ToDictionary(kv => kv.Key, kv => kv.Value!.GetValue<string>());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            // A broken file is only a lost memory: start again.
            effort = [];
        }
    }

    /// <summary>Remember the levels and save within a second.</summary>
    public void SetEffort(IReadOnlyDictionary<string, string> levels)
    {
        if (levels.Count == effort.Count && levels.All(kv => effort.TryGetValue(kv.Key, out string? v) && v == kv.Value)) return;
        effort = new Dictionary<string, string>(levels);
        if (!saveTimer.Enabled) saveTimer.Start();
    }

    public void Save()
    {
        var root = new JsonObject
        {
            ["version"] = 1,
            ["effort"] = new JsonObject(effort.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)JsonValue.Create(kv.Value)))),
        };
        string tmp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { }
        }
    }

    public void Dispose()
    {
        if (saveTimer.Enabled) Save();
        saveTimer.Dispose();
    }
}
