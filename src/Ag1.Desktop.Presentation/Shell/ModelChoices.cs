using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// What the model picker under the composer offers for one session (audit 2026-12-02, P1 and P11; v11, stage D), from
/// <c>model.list</c> for that session: each profile by its model's name with a muted word of where it runs, the session's own
/// marked, how much the model in use can think, and the store's problem in plain words. The menu lists exactly the models the owner
/// keeps shown (Settings → Models, 2026-12-03) and the one in use: the first nine each with its number key, any more under "More
/// models", grouped by provider. Never a key's reference: <c>model.list</c> has none.
/// </summary>
/// <param name="Profiles">The profiles, in the Host's order.</param>
/// <param name="InUse">The id of the profile the session talks to; null with none.</param>
/// <param name="Effort">The effort the session asks for; null when no profile is in use.</param>
/// <param name="Problem">What is wrong with the owner's store, in the Host's words; null when nothing is.</param>
public sealed record ModelChoices(IReadOnlyList<ModelChoice> Profiles, string? InUse, string? Effort, string? Problem)
{
    /// <summary>The most models the menu lists at its top, one per number key.</summary>
    public const int MainCount = 9;

    /// <summary>The efforts an Anthropic profile takes, lowest first, with their words.</summary>
    public static IReadOnlyList<(string Key, string Label)> Efforts { get; } = [.. ReasoningLevels.AnthropicEfforts.Select(static level => (level.Key, level.Label))];

    /// <summary>What the picker offers when nothing was read.</summary>
    public static ModelChoices None { get; } = new([], null, null, null);

    /// <summary>The Host enforces the new-chat default. An existing chat can still switch independently.</summary>
    public bool FixedForNewChats { get; init; }

    /// <summary>The profile the session talks to; null with none.</summary>
    public ModelChoice? Current => Profiles.FirstOrDefault(profile => string.Equals(profile.Id, InUse, StringComparison.Ordinal));

    /// <summary>What the picker's button says: the model's name; "No model" with none.</summary>
    public string Label => Current?.Name ?? "No model";

    /// <summary>How much the model in use can think; nothing when none is in use.</summary>
    public ReasoningLevels Reasoning => Current?.Reasoning ?? ReasoningLevels.None;

    /// <summary>Whether the effort can be chosen: the model in use has levels to choose from.</summary>
    public bool OffersEffort => Reasoning.Kind == ReasoningKind.Levels && Reasoning.Levels.Count > 1;

    /// <summary>The effort in words, as the slider and the chip say it; empty when none applies.</summary>
    public string EffortLabel => Reasoning.Kind == ReasoningKind.None ? string.Empty : Reasoning.Label(Effort);

    /// <summary>Where the session's effort stands among the model's levels.</summary>
    public int EffortIndex => Reasoning.IndexOf(Effort);

    /// <summary>The models listed at the top of the menu: the shown ones, the one in use always among them, at most nine.</summary>
    public IReadOnlyList<ModelChoice> Main
    {
        get
        {
            List<ModelChoice> shown = [.. Profiles.Where(static profile => profile.Shown || profile.InUse).Take(MainCount)];
            if (Current is { } current && !shown.Contains(current))
            {
                if (shown.Count == MainCount)
                {
                    shown.RemoveAt(MainCount - 1);
                }

                shown.Add(current);
            }

            return shown;
        }
    }

    /// <summary>
    /// The models shown beyond the first nine, under "More models", grouped by provider in the Host's order; a model the owner switched
    /// off in Settings → Models is in neither.
    /// </summary>
    public IReadOnlyList<(string Provider, IReadOnlyList<ModelChoice> Models)> More
    {
        get
        {
            IReadOnlyList<ModelChoice> main = Main;
            return
            [
                .. Profiles.Where(profile => (profile.Shown || profile.InUse) && !main.Contains(profile))
                    .GroupBy(static profile => profile.Provider, StringComparer.Ordinal)
                    .Select(static group => (group.Key, (IReadOnlyList<ModelChoice>)[.. group])),
            ];
        }
    }

    /// <summary>Everything the picker shows, in one string: two choices that show the same have the same signature.</summary>
    public string Signature => string.Join('|', Profiles.Select(static profile => profile.ToString())) + "|" + InUse + "|" + Effort + "|" + Problem + "|" + FixedForNewChats;

    /// <summary>What the menu names a local model by when its server runs none and no model is chosen for the menu.</summary>
    public const string NoLocalChosen = "No local model chosen";

    /// <summary>
    /// The choices <paramref name="listed"/> states, a local profile whose server serves nothing yet named by the model the local server
    /// would start (<paramref name="plans"/>, the same plan the start follows: the first model chosen with "Use in the model menu" that
    /// runs here), so that the menu and the start agree; as the Host names it when there is no plan.
    /// </summary>
    public static async Task<ModelChoices> OfAsync(ModelListBody listed, Func<CancellationToken, Task<LocalLaunchPlan?>>? plans, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listed);
        ModelChoices choices = Of(listed);
        if (plans is null || !listed.Profiles.Any(static profile => ModelChoice.UsesLibrary(profile) && profile.Served is null)
            || await plans(cancellationToken).ConfigureAwait(true) is not { } plan)
        {
            return choices;
        }

        string name = plan.Model.Length > 0 ? plan.Model : NoLocalChosen;
        return choices with { Profiles = [.. choices.Profiles.Select(choice => choice.Local && listed.Profiles.Any(profile => ModelChoice.UsesLibrary(profile) && profile.Served is null && string.Equals(profile.Id, choice.Id, StringComparison.Ordinal)) ? choice with { Name = name } : choice)] };
    }

    /// <summary>The choices <paramref name="listed"/> states.</summary>
    public static ModelChoices Of(ModelListBody listed)
    {
        ArgumentNullException.ThrowIfNull(listed);
        return new(
            [
                .. listed.Profiles
                    .Select(profile => ModelChoice.Of(profile, string.Equals(profile.Id, listed.InUse, StringComparison.Ordinal), listed.Models?.FirstOrDefault(info => string.Equals(info.Id, profile.Id, StringComparison.Ordinal))))
                    .Where(static choice => choice.Available || choice.InUse),
            ],
            listed.InUse,
            listed.Effort,
            listed.Problem is { Length: > 0 } problem ? problem : null)
        {
            FixedForNewChats = listed.Fixed == true && listed.SessionId is null,
        };
    }
}
