using MacropadCompanion.Core.Config;
using MacropadCompanion.Core.Input;

namespace MacropadCompanion.Core.Bindings;

/// <summary>Where the chosen action came from.</summary>
public enum BindingOrigin
{
    /// <summary>The binding of the profile of the foreground app.</summary>
    Profile,
    /// <summary>The common binding (no profile binding for this input).</summary>
    Global,
    /// <summary>The profile turns the common binding off with "action": null.</summary>
    TurnedOff,
    /// <summary>No binding for this input and press kind.</summary>
    None,
}

/// <summary>The result of choosing a binding: the profile of the foreground app (if any) and the action.</summary>
public sealed record Resolution(Profile? Profile, BindingOrigin Source, Binding? Binding)
{
    public ActionSpec? Action => Binding?.Action;
}

/// <summary>
/// Chooses the action for an input (requirement 02, chapter 4; requirement 03, chapter 2):
/// the first profile whose process matches the foreground app; its binding wins over the common one;
/// "action": null in the profile turns the common binding off; with no matching profile, only the common ones work.
/// </summary>
public static class BindingResolver
{
    /// <summary>The first profile that matches the process name, or null.</summary>
    public static Profile? FindProfile(AppConfig config, string? processName) =>
        string.IsNullOrWhiteSpace(processName) ? null : config.Profiles.FirstOrDefault(p => p.Matches(processName));

    public static Resolution Resolve(AppConfig config, string input, PressKind on, string? processName)
    {
        Profile? profile = FindProfile(config, processName);
        Binding? own = profile?.Bindings.FirstOrDefault(b => b.Input == input && b.On == on);
        if (own is not null)
            return new Resolution(profile, own.Action is null ? BindingOrigin.TurnedOff : BindingOrigin.Profile, own);

        Binding? common = config.Global.FirstOrDefault(b => b.Input == input && b.On == on);
        return common is null
            ? new Resolution(profile, BindingOrigin.None, null)
            : new Resolution(profile, BindingOrigin.Global, common);
    }
}
