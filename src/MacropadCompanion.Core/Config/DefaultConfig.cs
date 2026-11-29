namespace MacropadCompanion.Core.Config;

/// <summary>The sample config.jsonc that is written on the first start (requirement 02, chapter 8).</summary>
public static class DefaultConfig
{
    const string ResourceName = "MacropadCompanion.Core.DefaultConfig.jsonc";

    public static string Text
    {
        get
        {
            using Stream stream = typeof(DefaultConfig).Assembly.GetManifestResourceStream(ResourceName)
                ?? throw new InvalidOperationException($"The resource {ResourceName} is missing.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
