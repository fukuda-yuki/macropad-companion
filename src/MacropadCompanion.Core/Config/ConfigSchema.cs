namespace MacropadCompanion.Core.Config;

/// <summary>
/// config.schema.json, for completion and red underlines in the editor (requirement 02, chapter 9).
/// For now it only says that the root is an object, so that the "$schema" line of the sample finds a file.
/// A later issue generates the full schema from the C# types (D-031). The app rewrites the file when it differs.
/// </summary>
public static class ConfigSchema
{
    public const string FileName = "config.schema.json";

    public const string Text = """
        {
          "$schema": "http://json-schema.org/draft-07/schema#",
          "$comment": "Written by macropad-companion. Changes to this file are overwritten.",
          "title": "macropad-companion config.jsonc",
          "type": "object"
        }

        """;
}
