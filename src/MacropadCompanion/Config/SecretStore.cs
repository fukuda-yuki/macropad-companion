using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MacropadCompanion.Core.Status;

namespace MacropadCompanion.Config;

/// <summary>
/// secret.json: the token that the hooks send, so that only they are taken (research 05, chapter 4.2;
/// requirement 02, chapter 3). Made once and kept, so the hooks in settings.json stay valid. Never logged.
/// </summary>
internal static class SecretStore
{
    public const string FileName = "secret.json";

    /// <summary>The token, made and saved on the first call.</summary>
    public static string LoadOrCreate(string folder)
    {
        string path = Path.Combine(folder, FileName);
        try
        {
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path))?["token"]?.GetValue<string>() is { Length: >= 32 } token)
                return token;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }

        string made = HookProtocol.NewToken();
        string tmp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(folder);
            var root = new JsonObject { ["version"] = 1, ["token"] = made };
            File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { }
        }
        return made;
    }
}
