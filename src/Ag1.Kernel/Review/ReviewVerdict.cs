using System.Globalization;
using System.Text.Json;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Review;

/// <summary>
/// What one <c>verdict</c> call came to once its quotes were checked (2026-12-10): the findings that stand, the checked entries that
/// verified, the entries that did not and why, and what a verdict without a standing finding still lacks to pass. Final, it is the
/// review's outcome: passed only with no finding standing, nothing lacking and a verdict given at all.
/// </summary>
internal sealed record ReviewVerdict(
    IReadOnlyList<VerdictEntry> Standing,
    IReadOnlyList<VerdictEntry> Checked,
    IReadOnlyList<(VerdictEntry Entry, string Reason)> Unverified,
    IReadOnlyList<string> Lacking,
    int Call)
{
    /// <summary>The fewest verified checked entries a verdict without a standing finding needs to pass.</summary>
    public const int FewestChecked = 5;

    /// <summary>What a final verdict that falls short says.</summary>
    public const string NotEnough = "the review did not check enough to pass";

    /// <summary>Why a review that gave no final verdict failed, when it gave none; null otherwise.</summary>
    public string? Without { get; init; }

    /// <summary>Whether the review passed: a verdict given, no finding standing and nothing lacking.</summary>
    public bool Passed => Without is null && Standing.Count == 0 && Lacking.Count == 0;

    /// <summary>Why it failed, in one line; null when it passed.</summary>
    public string? Reason => Passed ? null
        : Without ?? (Standing.Count > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{Standing.Count} finding{(Standing.Count == 1 ? string.Empty : "s")} of the review stand{(Standing.Count == 1 ? "s" : string.Empty)}")
            : NotEnough + ": " + string.Join("; ", Lacking));

    /// <summary>A review that ended without any verdict, for <paramref name="why"/>.</summary>
    public static ReviewVerdict None(string why) => new([], [], [], [], 0) { Without = why };

    /// <summary>
    /// What a verdict without a standing finding lacks to pass: at least <see cref="FewestChecked"/> verified checked entries, and each
    /// of the goal's criteria quoted by a verified entry.
    /// </summary>
    public static IReadOnlyList<string> Shortfall(ReviewGoal goal, IReadOnlyList<VerdictEntry> verified)
    {
        ArgumentNullException.ThrowIfNull(goal);
        ArgumentNullException.ThrowIfNull(verified);
        var lacking = new List<string>();
        int checkedCount = verified.Count(static entry => !entry.IsFinding);
        if (checkedCount < FewestChecked)
        {
            lacking.Add(string.Create(CultureInfo.InvariantCulture, $"{checkedCount} checked entr{(checkedCount == 1 ? "y" : "ies")} verified, and a pass needs at least {FewestChecked}"));
        }

        HashSet<int> addressed = [.. verified.Where(static entry => ReviewPlace.Of(entry.RequirementAt).Kind == ReviewPlaceKind.Goal).SelectMany(entry => goal.CriteriaQuoting(entry.Requirement))];
        int[] open = [.. Enumerable.Range(1, goal.Criteria.Count).Where(number => !addressed.Contains(number))];
        if (open.Length > 0)
        {
            lacking.Add("no verified entry quotes criterion " + string.Join(", ", open.Select(number => string.Create(CultureInfo.InvariantCulture, $"{number} (\"{Clip(goal.Criteria[number - 1])}\")"))) + " with requirementAt goal");
        }

        return lacking;
    }

    /// <summary>The verdict as the review's artifact keeps it: the outcome, every list whole, each dropped entry with its reason.</summary>
    public JsonElement Record(int requests) => CognitionJson.Build(writer =>
    {
        writer.WriteString("outcome", Passed ? "passed" : "failed");
        if (Reason is { } reason)
        {
            writer.WriteString("reason", reason);
        }

        writer.WriteNumber("verdictCalls", Call);
        writer.WriteNumber("requests", requests);
        Entries(writer, "findings", Standing);
        Entries(writer, "checked", Checked);
        writer.WriteStartArray("dropped");
        foreach ((VerdictEntry entry, string why) in Unverified)
        {
            entry.Write(writer, why);
        }

        writer.WriteEndArray();
        writer.WriteStartArray("lacking");
        foreach (string lack in Lacking)
        {
            writer.WriteStringValue(lack);
        }

        writer.WriteEndArray();
    });

    private static void Entries(Utf8JsonWriter writer, string name, IReadOnlyList<VerdictEntry> entries)
    {
        writer.WriteStartArray(name);
        foreach (VerdictEntry entry in entries)
        {
            entry.Write(writer);
        }

        writer.WriteEndArray();
    }

    private static string Clip(string text) => text.Length <= 80 ? text : text[..77] + "...";
}
