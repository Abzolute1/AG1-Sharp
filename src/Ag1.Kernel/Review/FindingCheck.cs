using System.Globalization;

namespace Ag1.Kernel.Review;

/// <summary>
/// The mechanical check of one entry of a verdict (2026-12-10). The requirement's words must stand in the goal's own text, or in a file
/// the goal names within three lines of the line cited; the evidence's words must stand in a file of the workspace within three lines of
/// the line cited, or in what a command the reviewer ran in this review showed it. Each failure is said exactly, so the reviewer can
/// correct the entry or withdraw it.
/// </summary>
internal sealed class FindingCheck
{
    /// <summary>How far from the cited line a quote may begin.</summary>
    public const int Slack = 3;

    /// <summary>The most lines a quote is looked for over.</summary>
    public const int MostQuoteLines = 40;

    private readonly ReviewGoal _goal;
    private readonly ReviewSeen _seen;
    private readonly WorkspaceLines _files;

    public FindingCheck(ReviewGoal goal, ReviewSeen seen, WorkspaceLines files)
    {
        _goal = goal;
        _seen = seen;
        _files = files;
    }

    /// <summary>Why <paramref name="entry"/> does not verify; null when both its quotes stand where it says.</summary>
    public async Task<string?> ProblemAsync(VerdictEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return await RequirementAsync(entry, cancellationToken).ConfigureAwait(false) ?? await EvidenceAsync(entry, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string?> RequirementAsync(VerdictEntry entry, CancellationToken cancellationToken)
    {
        if (QuoteText.Normalize(entry.Requirement).Length < QuoteText.ShortestRequirement)
        {
            return string.Create(CultureInfo.InvariantCulture, $"the requirement's quote is shorter than {QuoteText.ShortestRequirement} characters: quote the goal's words that ask for it");
        }

        ReviewPlace place = ReviewPlace.Of(entry.RequirementAt);
        switch (place.Kind)
        {
            case ReviewPlaceKind.Goal:
                return QuoteText.Stands(_goal.Text, entry.Requirement) ? null : "the requirement's quote is not in the goal's text";
            case ReviewPlaceKind.File when !_goal.Names(place.Path!):
                return $"the file {place.Path} is not named by the goal: a requirement stands in the goal's text or in a file the goal names";
            case ReviewPlaceKind.File:
                return await InFileAsync(place, entry.Requirement, "requirement", cancellationToken).ConfigureAwait(false);
            default:
                return $"requirementAt '{entry.RequirementAt}' is neither goal nor path:line";
        }
    }

    private async Task<string?> EvidenceAsync(VerdictEntry entry, CancellationToken cancellationToken)
    {
        ReviewPlace place = ReviewPlace.Of(entry.EvidenceAt);
        switch (place.Kind)
        {
            case ReviewPlaceKind.Command:
                IReadOnlyList<string> outputs = _seen.Outputs(entry.Command ?? string.Empty);
                return outputs.Count == 0 ? $"the command '{entry.Command}' was not run in this review: cite a command exactly as you ran it"
                    : outputs.Any(output => QuoteText.Stands(output, entry.Evidence)) ? null
                    : $"the output of '{entry.Command}' did not contain the evidence's quote";
            case ReviewPlaceKind.File:
                return await InFileAsync(place, entry.Evidence, "evidence", cancellationToken).ConfigureAwait(false);
            default:
                return $"evidenceAt '{entry.EvidenceAt}' is neither path:line nor command";
        }
    }

    /// <summary>Whether <paramref name="quote"/> stands in the file at the place, beginning within <see cref="Slack"/> lines of its line.</summary>
    private async Task<string?> InFileAsync(ReviewPlace place, string quote, string which, CancellationToken cancellationToken)
    {
        int spans = Math.Min(MostQuoteLines, Math.Max(QuoteText.Lines(quote), place.Last - place.First + 1));
        int first = Math.Max(1, place.First - Slack);
        (string text, string? problem) = await _files.WindowAsync(place.Path!, first, place.First + Slack + spans - first, cancellationToken).ConfigureAwait(false);
        return problem is not null ? $"{place.Path}: {problem}"
            : QuoteText.Stands(text, quote) ? null
            : string.Create(CultureInfo.InvariantCulture, $"the {which}'s quote was not found within {Slack} lines of {place.Path}:{place.First}");
    }
}
