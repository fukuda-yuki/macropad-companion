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

    /// <summary>
    /// Edit distance where swapping two neighbouring letters counts as one edit ("pda" -> "pad"),
    /// because that is a common typing mistake (optimal string alignment distance).
    /// </summary>
    internal static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        }
        return d[a.Length, b.Length];
    }

    public static string WithHint(string message, string typed, IEnumerable<string> known)
    {
        string? s = Suggest(typed, known);
        return s is null ? message : $"{message}「{s}」ですか。";
    }
}
