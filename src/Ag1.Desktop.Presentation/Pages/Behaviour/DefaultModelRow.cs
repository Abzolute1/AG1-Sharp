using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One model a new session can start with, on Models → Defaults: its name, one muted line (its provider and where it runs, the reasoning
/// levels it has), whether it is the one new sessions start with now, and the reasoning level new sessions of it start at (2026-12-03:
/// the owner's for the model, or the model's own), as the Host holds it for new sessions.
/// </summary>
public sealed partial class DefaultModelRow : ObservableObject
{
    public DefaultModelRow(string id, string name, string line, ReasoningLevels reasoning, bool offersUltra = false)
    {
        Id = id;
        Name = name;
        Line = line;
        Reasoning = reasoning;
        OffersUltra = offersUltra;
    }

    /// <summary>Whether the model offers Ultra, the harness's own orchestrated agents (cloud models only).</summary>
    public bool OffersUltra { get; }

    /// <summary>Whether a level can be chosen for it: it has levels, or a switch, this build can send.</summary>
    public bool HasLevels => Reasoning.Kind != ReasoningKind.None;

    /// <summary>The level new sessions of it start at, by its key; null when they start at the model's own.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LevelIndex), nameof(LevelLine))]
    public partial string? Level { get; set; }

    /// <summary>The choices of the level: the model's own first ("The model's own, High"), then each of its levels, lowest first.</summary>
    public IReadOnlyList<string> LevelChoices => [Own, .. Reasoning.Levels.Select(static level => level.Label)];

    /// <summary>Where <see cref="Level"/> stands among <see cref="LevelChoices"/>: 0 for the model's own.</summary>
    public int LevelIndex => Reasoning.Levels.Select(static level => level.Key).ToList().IndexOf(Level ?? string.Empty) + 1;

    /// <summary>The line under its name in Reasoning: "New sessions start at Medium", or at the model's own level.</summary>
    public string LevelLine => LevelIndex > 0
        ? "New sessions start at " + Reasoning.Levels[LevelIndex - 1].Label + "."
        : "New sessions start at the model's own level" + (Reasoning.Default is { } own ? ", " + Reasoning.Label(own) : string.Empty) + ".";

    /// <summary>The automation id of its level's choice.</summary>
    public string LevelId => "models.default-level." + Id;

    private string Own => Reasoning.Default is { } own ? "The model's own, " + Reasoning.Label(own) : "The model's own";

    /// <summary>The profile's id, which <c>model.set</c> takes.</summary>
    public string Id { get; }

    /// <summary>The model's name.</summary>
    public string Name { get; }

    /// <summary>Its provider and where it runs, and its reasoning levels: "Anthropic · in the cloud · reasoning from Low to Max".</summary>
    public string Line { get; }

    /// <summary>The reasoning levels the Host lists for it; none when it has none this build can send.</summary>
    public ReasoningLevels Reasoning { get; }

    /// <summary>Whether new sessions start with it.</summary>
    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    /// <summary>The automation id of its row.</summary>
    public string AutomationId => "models.default." + Id;

    /// <summary>What a screen reader says of its row.</summary>
    public string AccessibleName => Name + ", " + Line + (IsChosen ? ", new sessions start with it" : string.Empty);

    /// <summary>The levels as a row's line says them: "reasoning from Low to Max"; empty for none.</summary>
    public static string LevelsWords(ReasoningLevels reasoning)
    {
        ArgumentNullException.ThrowIfNull(reasoning);
        return reasoning switch
        {
            { Kind: ReasoningKind.Toggle } => "reasoning on or off",
            { Kind: ReasoningKind.Levels, Levels.Count: > 1 } => "reasoning from " + reasoning.Levels[0].Label + " to " + reasoning.Levels[^1].Label,
            _ => string.Empty,
        };
    }
}
