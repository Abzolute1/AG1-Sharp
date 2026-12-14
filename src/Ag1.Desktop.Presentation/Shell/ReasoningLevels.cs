using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// How much a model thinks, as the model menu offers it (v11, stage D): the levels the model really supports, lowest first, each with
/// the word the effort slider shows; or a plain on and off; or nothing. It is the one adapter between what <c>model.list</c> states
/// and what the menu draws. Today <c>model.list</c> names no levels, so an Anthropic profile has the five named efforts the profile
/// accepts (<c>ModelEffortWords</c>) and every other profile has none; when the Host states a model's levels (the provider catalog's
/// <c>reasoning</c> object, <c>model.list</c>'s <c>models</c>), <see cref="Of(ModelReasoningBody)"/> reads them instead and nothing else changes.
/// </summary>
/// <param name="Kind">Levels, a switch, or nothing to choose.</param>
/// <param name="Levels">The levels, lowest first; for a switch, off then on; empty for none.</param>
/// <param name="Default">The key of the level the model uses when none is chosen; null when unknown.</param>
public sealed record ReasoningLevels(ReasoningKind Kind, IReadOnlyList<ReasoningLevel> Levels, string? Default)
{
    /// <summary>The five efforts an Anthropic profile accepts, lowest first.</summary>
    public static IReadOnlyList<ReasoningLevel> AnthropicEfforts { get; } =
    [
        new("low", "Low"),
        new("medium", "Medium"),
        new("high", "High"),
        new("xhigh", "Extra high"),
        new("max", "Max"),
    ];

    /// <summary>A model that offers nothing to choose.</summary>
    public static ReasoningLevels None { get; } = new(ReasoningKind.None, [], null);

    /// <summary>The levels of <paramref name="profile"/>, as far as the Host states them.</summary>
    public static ReasoningLevels Of(ModelProfileBody profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return string.Equals(profile.Protocol, ModelProtocols.Anthropic, StringComparison.Ordinal)
            ? new ReasoningLevels(ReasoningKind.Levels, AnthropicEfforts, "high")
            : None;
    }

    /// <summary>
    /// The levels the Host states of a model (provider setup of 2026-12-03): the exact levels with their labels when this build sends
    /// one on the wire it uses for the model; a plain on and off as a switch; nothing when the model has no reasoning control, or when
    /// its levels cannot be sent, since a level that does nothing is never offered.
    /// </summary>
    public static ReasoningLevels Of(ModelReasoningBody reasoning)
    {
        ArgumentNullException.ThrowIfNull(reasoning);
        ReasoningLevel[] levels = [.. reasoning.Levels.Select(static level => new ReasoningLevel(level.Value, level.Label.Length > 0 ? level.Label : LabelOf(level.Value)))];
        if (!reasoning.Controllable || levels.Length < 2 || string.Equals(reasoning.Kind, ProviderWords.NoReasoning, StringComparison.Ordinal))
        {
            return None;
        }

        bool toggle = levels.Length == 2 && string.Equals(reasoning.Kind, ProviderWords.ToggleEffort, StringComparison.Ordinal) && levels.Any(static level => level.Key is "none" or "off");
        return new ReasoningLevels(toggle ? ReasoningKind.Toggle : ReasoningKind.Levels, levels, reasoning.Default);
    }

    /// <summary>The word a level's key is shown as: the known words, else the key itself with a capital.</summary>
    public static string LabelOf(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key switch
        {
            "none" => "Off",
            "minimal" => "Minimal",
            "low" => "Low",
            "medium" => "Medium",
            "high" => "High",
            "xhigh" => "Extra high",
            "max" => "Max",
            _ when key.Length > 0 => char.ToUpperInvariant(key[0]) + key[1..],
            _ => key,
        };
    }

    /// <summary>Where the level <paramref name="key"/> stands among <see cref="Levels"/>; the default's place when it is not one; else the last.</summary>
    public int IndexOf(string? key)
    {
        int found = FindIndex(key);
        return found >= 0 ? found : FindIndex(Default) is var fallback and >= 0 ? fallback : Math.Max(0, Levels.Count - 1);
    }

    /// <summary>The word of <paramref name="key"/> among these levels; empty when it is not one and there are none.</summary>
    public string Label(string? key) => Levels.Count == 0 ? string.Empty : Levels[IndexOf(key)].Label;

    private int FindIndex(string? key)
    {
        for (int index = 0; index < Levels.Count; index++)
        {
            if (string.Equals(Levels[index].Key, key, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }
}
