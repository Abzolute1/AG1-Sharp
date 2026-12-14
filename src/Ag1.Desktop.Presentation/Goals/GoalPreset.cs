using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Goals;

/// <summary>
/// A goal's budget as the composer offers it (plan revision 165, row D-P8-87): Standard, the Host's defaults; Long; Overnight; No limit,
/// which runs until the goal is done, paused or cancelled (the owner, 2026-12-05, row D-P8-115); or Custom, four numbers of the owner's own,
/// each of which may be left empty for no limit. There is no highest limit: a limit only pauses the goal, which the owner can raise.
/// </summary>
/// <param name="Key">Its key: <c>standard</c>, <c>long</c>, <c>overnight</c>, <c>unlimited</c> or <c>custom</c>.</param>
/// <param name="Label">Its name in the menu.</param>
/// <param name="Budgets">Its budgets; for Custom, the owner's. A member that is absent has no limit.</param>
public sealed record GoalPreset(string Key, string Label, GoalBudgetBody Budgets)
{
    /// <summary>The key of Custom.</summary>
    public const string CustomKey = "custom";

    /// <summary>The Host's default budgets (<c>GoalSpec.DefaultBudgets</c>): 2,000,000 tokens, 4 hours, 500 tool calls, 300 model requests.</summary>
    public static GoalBudgetBody Defaults { get; } = new(2_000_000, 14_400_000, 500, 300);

    /// <summary>The Host's defaults: a few hours of a cloud model's work, and what a goal on a priced model starts with.</summary>
    public static GoalPreset Standard { get; } = new("standard", "Standard", Defaults);

    /// <summary>A working day: three times the tokens, tool calls and requests, ten hours.</summary>
    public static GoalPreset LongRun { get; } = new("long", "Long", new(6_000_000, 36_000_000, 1_500, 900));

    /// <summary>A night of a model on this PC, where one request can take minutes: sixteen hours of work, so that the night ends before the time does.</summary>
    public static GoalPreset Overnight { get; } = new("overnight", "Overnight", new(20_000_000, 57_600_000, 5_000, 3_000));

    /// <summary>No limit on anything (row D-P8-115): what a goal on a model that costs nothing starts with.</summary>
    public static GoalPreset NoLimit { get; } = new("unlimited", "No limit", new());

    /// <summary>The presets the menu offers, in its order; Custom follows them.</summary>
    public static IReadOnlyList<GoalPreset> Offered { get; } = [Standard, LongRun, Overnight, NoLimit];

    /// <summary>The preset of <paramref name="key"/>; Standard for an unknown one.</summary>
    public static GoalPreset Of(string? key) => Offered.FirstOrDefault(preset => string.Equals(preset.Key, key, StringComparison.Ordinal)) ?? Standard;

    /// <summary>The preset a new goal starts with by the Host's rule (row D-P8-115): Standard on a priced model, No limit otherwise.</summary>
    public static GoalPreset DefaultFor(bool priced) => priced ? Standard : NoLimit;

    /// <summary>Its numbers in one line, as the menu shows them under its name.</summary>
    public string Line => ReferenceEquals(this, NoLimit) ? "Runs until it is done, paused or cancelled" : Describe(Budgets);

    /// <summary>Whether <paramref name="budgets"/> has no limit at all.</summary>
    public static bool Unlimited(GoalBudgetBody budgets)
    {
        ArgumentNullException.ThrowIfNull(budgets);
        return budgets is { Tokens: null, WallClockMs: null, ToolCalls: null, ModelRequests: null };
    }

    /// <summary>Budgets in one line: <c>2 million tokens · 4 hours · 500 tool calls · 300 requests</c>; one without a limit says so.</summary>
    public static string Describe(GoalBudgetBody budgets)
    {
        ArgumentNullException.ThrowIfNull(budgets);
        return Unlimited(budgets) ? "No limit" : string.Join(
            " · ",
            budgets.Tokens is { } tokens ? Tokens(tokens) + " tokens" : "no token limit",
            budgets.WallClockMs is { } time ? Hours(time) : "no time limit",
            budgets.ToolCalls is { } tools ? Count(tools, "tool call") : "no tool call limit",
            budgets.ModelRequests is { } requests ? Count(requests, "request") : "no request limit");
    }

    /// <summary>A number of tokens in short words: <c>950,000</c>, <c>2 million</c>, <c>1.5 million</c>.</summary>
    public static string Tokens(long tokens) => tokens >= 1_000_000
        ? (tokens / 1_000_000d).ToString("0.#", CultureInfo.CurrentCulture) + " million"
        : tokens.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>A time budget in hours: <c>4 hours</c>, <c>1 hour</c>, <c>2.5 hours</c>.</summary>
    public static string Hours(long milliseconds)
    {
        double hours = milliseconds / 3_600_000d;
        return hours.ToString("0.#", CultureInfo.CurrentCulture) + (Math.Abs(hours - 1) < 0.05 ? " hour" : " hours");
    }

    /// <summary>A count with its noun: <c>1 tool call</c>, <c>500 tool calls</c>.</summary>
    public static string Count(long count, string noun) => count.ToString("N0", CultureInfo.CurrentCulture) + " " + noun + (count == 1 ? string.Empty : "s");
}
