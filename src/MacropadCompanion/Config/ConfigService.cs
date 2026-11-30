using System.Text;
using MacropadCompanion.Core.Config;
using MacropadCompanion.Logging;

namespace MacropadCompanion.Config;

/// <summary>
/// Reads config.jsonc, watches it, and reads it again after a save (design 01, chapter 8; D-031).
/// A good file replaces the whole settings at once. A bad file keeps the previous settings,
/// and the errors are reported with their lines. Create and use it on the UI thread.
/// </summary>
internal sealed class ConfigService : IDisposable
{
    const int DebounceMs = 300;

    readonly string folder;
    readonly Action<Action> post;
    readonly System.Windows.Forms.Timer debounce = new() { Interval = DebounceMs };
    FileSystemWatcher? watcher;

    /// <param name="folder">The settings folder.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    public ConfigService(string folder, Action<Action> post)
    {
        this.folder = folder;
        this.post = post;
        debounce.Tick += (_, _) => { debounce.Stop(); Reload(); };
    }

    public string ConfigPath => Path.Combine(folder, ConfigReader.FileName);

    /// <summary>The settings in use. Null when the file has had errors since the start.</summary>
    public AppConfig? Current { get; private set; }

    /// <summary>The result of the last read, good or bad.</summary>
    public ConfigResult? LastResult { get; private set; }

    /// <summary>A read finished. The bool is true when the settings in use changed.</summary>
    public event Action<ConfigResult, bool>? Loaded;

    /// <summary>Create the folder and the sample, read the settings, and start watching.</summary>
    public void Start()
    {
        Directory.CreateDirectory(folder);
        WriteIfMissing(ConfigPath, DefaultConfig.Text);
        WriteSchema();
        Reload();

        watcher = new FileSystemWatcher(folder)
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
            IncludeSubdirectories = false,
        };
        watcher.Changed += OnFileEvent;
        watcher.Created += OnFileEvent;
        watcher.Renamed += OnFileEvent;
        // A deleted config.jsonc is read again too: the read finds no file and writes the first form back (#84).
        watcher.Deleted += OnFileEvent;
        watcher.Error += (_, _) => post(Schedule);
        watcher.EnableRaisingEvents = true;
    }

    void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        bool ours = IsConfig(e.Name) || (e is RenamedEventArgs r && IsConfig(r.OldName));
        if (ours) post(Schedule);
    }

    static bool IsConfig(string? name) => string.Equals(name, ConfigReader.FileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Read again after the file has been quiet for 300 ms (editors write several times per save).</summary>
    void Schedule()
    {
        debounce.Stop();
        debounce.Start();
    }

    /// <summary>Read the file now.</summary>
    public void Reload()
    {
        string? text = ReadText(out string? readError);
        ConfigResult result = text is null
            ? new ConfigResult(null, [new ConfigMessage(ConfigReader.FileName, 0, readError!)], [])
            : ConfigReader.Read(text);
        LastResult = result;
        bool changed = false;
        if (result.Ok)
        {
            Current = result.Config;
            changed = true;
            Log.Write("config", ("result", "ok"), ("warnings", result.Warnings.Count));
        }
        else
        {
            Log.Write("config", ("result", "error"), ("errors", result.Errors.Count), ("first", result.Errors[0]));
        }
        Loaded?.Invoke(result, changed);
    }

    string? ReadText(out string? error)
    {
        error = null;
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(ConfigPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                return reader.ReadToEnd();
            }
            catch (FileNotFoundException)
            {
                error = "設定ファイルがなく、最初の形も書き出せませんでした。設定のフォルダに書き込めるかを確かめてください。";
                WriteIfMissing(ConfigPath, DefaultConfig.Text);
                if (attempt >= 1) return null;
            }
            catch (IOException e) when (attempt < 3)
            {
                // The editor may still hold the file. Try again shortly.
                error = e.Message;
                Thread.Sleep(100);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                error = $"設定ファイルを読めませんでした（{e.GetType().Name}）。";
                return null;
            }
        }
    }

    /// <summary>
    /// Put the first form of config.jsonc back, only when the owner asks from the tray menu (D-039).
    /// The old file is kept next to it as config-<date>.jsonc.bak, so nothing is lost. The watcher reads the new file.
    /// Returns the name of the kept file, or null with an error.
    /// </summary>
    public string? ResetToDefault(out string? error)
    {
        error = null;
        string? kept = null;
        try
        {
            if (File.Exists(ConfigPath))
            {
                kept = $"config-{DateTime.Now:yyyyMMdd-HHmmss}.jsonc.bak";
                File.Move(ConfigPath, Path.Combine(folder, kept), overwrite: false);
            }
            WriteIfMissing(ConfigPath, DefaultConfig.Text);
            Log.Write("config", ("reset", "default"), ("kept", kept));
            return kept ?? "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error = $"設定ファイルを戻せませんでした（{e.GetType().Name}）。";
            return null;
        }
    }

    /// <summary>Write the file through a temporary file and a rename, only when it does not exist.</summary>
    static void WriteIfMissing(string path, string text)
    {
        if (File.Exists(path)) return;
        string tmp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: false);
            Log.Write("config", ("wrote", Path.GetFileName(path)));
        }
        catch (IOException) { }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { }
        }
    }

    void WriteSchema()
    {
        string path = Path.Combine(folder, ConfigSchema.FileName);
        try
        {
            if (File.Exists(path) && File.ReadAllText(path) == ConfigSchema.Text) return;
            string tmp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(tmp, ConfigSchema.Text, new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        watcher?.Dispose();
        debounce.Dispose();
    }
}
