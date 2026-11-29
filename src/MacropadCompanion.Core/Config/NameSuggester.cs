namespace MacropadCompanion.Core.Config;

/// <summary>Finds the known name closest to a mistyped one ("focusImput" -> "focusInput").</summary>
public static class NameSuggester
{
    public static string? Suggest(string typed, IEnumerable<string> known)
    {
        string? best = null;
        int bestDistance = int.MaxValue;
        foreach (string k in known)
        {
            int d = Distance(typed.ToLowerInvariant(), k.ToLowerInvariant());
            if (d < bestDistance) { best = k; bestDistance = d; }
        }
        int limit = Math.Max(1, Math.Min(3, typed.Length / 3));
        return best is not null && bestDistance <= limit ? best : null;
    }

    /// <summary>Levenshtein distance.</summary>
    internal static int Distance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    public static string WithHint(string message, string typed, IEnumerable<string> known)
    {
        string? s = Suggest(typed, known);
        return s is null ? message : $"{message}「{s}」ですか。";
    }
}
