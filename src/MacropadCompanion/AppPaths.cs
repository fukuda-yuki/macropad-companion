namespace MacropadCompanion;

/// <summary>Where the app keeps its files (requirement 02, chapter 3; requirement 06, chapter 4.1).</summary>
internal static class AppPaths
{
    public const string Name = "macropad-companion";

    /// <summary>%APPDATA%\macropad-companion: settings the owner edits.</summary>
    public static string SettingsFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Name);

    /// <summary>%LOCALAPPDATA%\macropad-companion\logs</summary>
    public static string LogFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name, "logs");

    public static string Version { get; } = ReadVersion();

    static string ReadVersion()
    {
        string? v = typeof(AppPaths).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion;
        // Drop the "+<commit>" part that the SDK adds.
        return v is null ? "?" : v.Split('+')[0];
    }
}
