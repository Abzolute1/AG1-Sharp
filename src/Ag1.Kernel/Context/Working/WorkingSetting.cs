using System.Globalization;
using Ag1.Contracts.Events;

namespace Ag1.Kernel.Context.Working;

/// <summary>
/// How much of the model's window a session works in, as the owner chose it for a model or a session (context pass 2B): Auto, Lean,
/// Balanced, Roomy, or a ceiling in tokens. It is not part of the configuration key: choosing another one changes when the next rewrite
/// comes and how far it goes, never a byte that was sent.
/// </summary>
/// <param name="Mode">The mode.</param>
/// <param name="Ceiling">For <see cref="WorkingMode.Fixed"/> only: the ceiling in tokens, <see cref="MinCeiling"/> to <see cref="MaxCeiling"/>.</param>
public sealed record WorkingSetting(WorkingMode Mode, int? Ceiling = null)
{
    /// <summary>The smallest ceiling the owner may give.</summary>
    public const int MinCeiling = 4_096;

    /// <summary>The largest ceiling the owner may give.</summary>
    public const int MaxCeiling = 10_000_000;

    /// <summary>The words of the modes on the wire and in settings files.</summary>
    public const string AutoWord = "auto", LeanWord = "lean", BalancedWord = "balanced", RoomyWord = "roomy", FixedWord = "fixed";

    /// <summary>The default: the harness decides.</summary>
    public static WorkingSetting Auto { get; } = new(WorkingMode.Auto);

    /// <summary>The word of the mode.</summary>
    public string Word => WordOf(Mode);

    /// <summary>The word of <paramref name="mode"/>.</summary>
    public static string WordOf(WorkingMode mode) => mode switch
    {
        WorkingMode.Lean => LeanWord,
        WorkingMode.Balanced => BalancedWord,
        WorkingMode.Roomy => RoomyWord,
        WorkingMode.Fixed => FixedWord,
        _ => AutoWord,
    };

    /// <summary>
    /// The setting a word and an optional ceiling name, or null with what is wrong in <paramref name="problem"/>. A ceiling goes with
    /// <c>fixed</c> and nothing else.
    /// </summary>
    public static WorkingSetting? Parse(string? word, int? ceiling, out string? problem)
    {
        WorkingMode? mode = word switch
        {
            AutoWord => WorkingMode.Auto,
            LeanWord => WorkingMode.Lean,
            BalancedWord => WorkingMode.Balanced,
            RoomyWord => WorkingMode.Roomy,
            FixedWord => WorkingMode.Fixed,
            _ => null,
        };
        problem = mode switch
        {
            null => $"The working memory is one of {AutoWord}, {LeanWord}, {BalancedWord}, {RoomyWord} or {FixedWord}.",
            WorkingMode.Fixed when ceiling is not (>= MinCeiling and <= MaxCeiling) =>
                string.Create(CultureInfo.InvariantCulture, $"A fixed working memory needs a ceiling of {MinCeiling:N0} to {MaxCeiling:N0} tokens."),
            not WorkingMode.Fixed when ceiling is not null => "Only a fixed working memory takes a ceiling.",
            _ => null,
        };
        return problem is null ? new WorkingSetting(mode!.Value, ceiling) : null;
    }
}
