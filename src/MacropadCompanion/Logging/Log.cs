using System.Globalization;
using System.Text;

namespace MacropadCompanion.Logging;

/// <summary>
/// A daily log file in %LOCALAPPDATA%\macropad-companion\logs, kept for 7 days (design 01, chapter 9).
/// Write only safe fields: input names, profile ids, action types, results, error texts of the app.
/// Never write prompts, typed text, file paths of the owner, or tokens (requirement 06, chapter 2.3; D-015).
/// </summary>
internal static class Log
{
    const int KeepDays = 7;
    static readonly object Gate = new();
    static string folder = AppPaths.LogFolder;

    /// <summary>For tests: write to another folder.</summary>
    internal static void UseFolder(string path) { lock (Gate) folder = path; }

    static bool stopped;

    /// <summary>Write nothing more, so the log folder can be deleted ("アンインストールの準備").</summary>
    public static void Stop() { lock (Gate) stopped = true; }

    public static void Write(string kind, params (string Name, object? Value)[] fields)
    {
        var line = new StringBuilder();
        line.Append(DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture)).Append('\t').Append(kind);
        foreach ((string name, object? value) in fields)
        {
            if (value is null) continue;
            line.Append('\t').Append(name).Append('=').Append(Clean(Convert.ToString(value, CultureInfo.InvariantCulture)));
        }
        line.Append(Environment.NewLine);
        lock (Gate)
        {
            if (stopped) return;
            try
            {
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder, $"{DateTime.Now:yyyy-MM-dd}.log"), line.ToString(), Encoding.UTF8);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Delete log files older than 7 days.</summary>
    public static void DeleteOld()
    {
        lock (Gate)
        {
            try
            {
                if (!Directory.Exists(folder)) return;
                DateTime limit = DateTime.Now.Date.AddDays(-KeepDays);
                foreach (string file in Directory.EnumerateFiles(folder, "*.log"))
                {
                    if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime day)
                        && day < limit)
                        File.Delete(file);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    static string Clean(string? s) => (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
}
