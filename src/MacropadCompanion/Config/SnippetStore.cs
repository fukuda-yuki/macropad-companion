using System.Text;
using MacropadCompanion.Core.Config;

namespace MacropadCompanion.Config;

/// <summary>
/// app-settings.json: the snippets that the settings window changes (D-023). The file is read again each time
/// the list opens, so a change by hand is used too. When the file is broken, the last good snippets stay in use
/// and the file is not written over. A save keeps the file before it as app-settings.json.bak. Use it on the UI thread.
/// </summary>
internal sealed class SnippetStore(string folder)
{
    readonly string path = Path.Combine(folder, AppSettings.FileName);
    AppSettings current = AppSettings.Empty;
    DateTime readStamp;
    long readLength = -1;

    public string FilePath => path;

    /// <summary>The snippets in use (the last good ones).</summary>
    public AppSettings Current => current;

    /// <summary>
    /// Read the file when it changed since the last read. When it is missing, write the sample first.
    /// Returns the problems of the file, or an empty list.
    /// </summary>
    public IReadOnlyList<ConfigMessage> Load()
    {
        try
        {
            if (!File.Exists(path))
            {
                Save(AppSettings.Sample);
                return [];
            }
            var info = new FileInfo(path);
            if (info.LastWriteTimeUtc == readStamp && info.Length == readLength) return [];
            string text = File.ReadAllText(path);
            (AppSettings? read, IReadOnlyList<ConfigMessage> errors) = AppSettings.Read(text);
            if (read is null) return errors;
            current = read;
            readStamp = info.LastWriteTimeUtc;
            readLength = info.Length;
            return [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [new ConfigMessage(AppSettings.FileName, 0, $"決まり文句のファイルを読めませんでした（{e.Message}）")];
        }
    }

    /// <summary>Write the snippets through a temporary file and a rename, and use them. Returns null, or the problem.</summary>
    public string? Save(AppSettings settings)
    {
        string tmp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(tmp, settings.ToJson(), new UTF8Encoding(false));
            if (File.Exists(path)) File.Copy(path, path + ".bak", overwrite: true);
            File.Move(tmp, path, overwrite: true);
            current = settings;
            var info = new FileInfo(path);
            readStamp = info.LastWriteTimeUtc;
            readLength = info.Length;
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"決まり文句を保存できませんでした（{e.Message}）";
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { }
        }
    }
}
