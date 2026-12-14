using System.Text;
using Ag1.Contracts.Events;

namespace Ag1.Kernel.Review;

/// <summary>
/// The goal a review judges the work against (2026-12-10), exactly as its start recorded it: the objective, each criterion and each
/// requirement. A requirement's quote stands in this text, or in a file it names.
/// </summary>
internal sealed class ReviewGoal
{
    public ReviewGoal(GoalStarted started)
    {
        ArgumentNullException.ThrowIfNull(started);
        Started = started;
        var text = new StringBuilder(started.Objective);
        foreach (string criterion in started.Criteria)
        {
            text.Append('\n').Append(criterion);
        }

        foreach (GoalRequirement requirement in started.Requirements ?? [])
        {
            text.Append('\n').Append(requirement.Text);
        }

        Text = text.ToString();
        _paths = QuoteText.Path(Text);
    }

    private readonly string _paths;

    /// <summary>The goal's start.</summary>
    public GoalStarted Started { get; }

    /// <summary>The goal's own text: its objective, its criteria and its requirements, one after another.</summary>
    public string Text { get; }

    /// <summary>The goal's criteria, as recorded.</summary>
    public IReadOnlyList<string> Criteria => Started.Criteria;

    /// <summary>Whether the goal's text names the file <paramref name="path"/>, slashes either way.</summary>
    public bool Names(string path) => QuoteText.Path(path) is { Length: > 0 } named && _paths.Contains(named, StringComparison.OrdinalIgnoreCase);

    /// <summary>The criteria, by their number from 1, that the requirement quote <paramref name="quote"/> stands in.</summary>
    public IEnumerable<int> CriteriaQuoting(string quote) =>
        Enumerable.Range(0, Started.Criteria.Count).Where(index => QuoteText.Stands(Started.Criteria[index], quote)).Select(static index => index + 1);
}
