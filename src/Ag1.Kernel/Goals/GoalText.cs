using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// A goal's text as the model has it (the owner, 2026-12-05, row D-P8-119): the goal's first turn has the whole statement as its prompt;
/// the <c>&lt;goal&gt;</c> section of every request shows an objective of up to <see cref="WholeUnits"/> characters and each criterion of up
/// to <see cref="CriterionUnits"/> whole, as before. A goal with a longer one keeps its whole statement as an artifact of the session,
/// recorded in the batch that starts it, and the section shows the beginning and the line that says where all of it is. An artifact is
/// never shortened or set aside by the age of the conversation, it is read with the <c>artifact</c> tool the model already has, and the
/// journal keeps it across a restart and a resumed goal.
/// </summary>
internal static class GoalText
{
    /// <summary>The longest objective the section shows whole: the old maximum of a goal's objective, so a request pays no more than before.</summary>
    public const int WholeUnits = 2_000;

    /// <summary>The longest criterion the section shows whole: the old maximum of a criterion.</summary>
    public const int CriterionUnits = 600;

    /// <summary>The tool a goal's artifact names: the goal, not a tool the model called; its selector is the goal's id.</summary>
    public const string Tool = "goal";

    /// <summary>Whether the section shows only the beginning of the goal's text, which is then kept whole as an artifact.</summary>
    public static bool Shortened(GoalStarted started)
    {
        ArgumentNullException.ThrowIfNull(started);
        return started.Objective.Length > WholeUnits
            || started.Criteria.Any(static criterion => criterion.Length > CriterionUnits)
            || (started.Requirements ?? []).Any(static requirement => requirement.Text.Length > CriterionUnits);
    }

    /// <summary>The artifact of the whole statement <paramref name="stored"/> of <paramref name="goal"/>, recorded in turn <paramref name="turn"/>.</summary>
    public static ArtifactRecorded Record(ArtifactId id, BlobReference stored, GoalId goal, TurnId turn, long messageSeq) =>
        new(id, ArtifactKind.Payload, stored.Digest, stored.Size, Tool, TurnId: turn, Selector: TypedId.Format(goal), MessageSeq: Math.Max(1, messageSeq));

    /// <summary>The artifact that keeps the whole text of <paramref name="goal"/>; null for a goal shown whole.</summary>
    public static ArtifactRecorded? Find(ArtifactShelf? shelf, GoalId goal)
    {
        if (shelf is null)
        {
            return null;
        }

        string selector = TypedId.Format(goal);
        return shelf.Newest.FirstOrDefault(artifact => artifact.Kind == ArtifactKind.Payload
            && string.Equals(artifact.Tool, Tool, StringComparison.Ordinal)
            && string.Equals(artifact.Selector, selector, StringComparison.Ordinal));
    }

    /// <summary>The section's line that says the goal's text goes on, and how to read all of it.</summary>
    public static string ContinuesLine(ArtifactRecorded whole, GoalStarted started)
    {
        ArgumentNullException.ThrowIfNull(whole);
        ArgumentNullException.ThrowIfNull(started);
        string id = TypedId.Format(whole.ArtifactId);
        long units = started.Objective.Length + started.Criteria.Sum(static criterion => (long)criterion.Length) + (started.Requirements ?? []).Sum(static requirement => (long)requirement.Id.Length + requirement.Text.Length + requirement.VerifierId.Length);
        return string.Create(CultureInfo.InvariantCulture, $"the goal's text goes on past what is shown here: all of it ({units} characters) is artifact {id}; read it with artifact op read, id {id}");
    }

    /// <summary>
    /// The goal as an approval question names it (row D-P8-121): its id and its objective, whole up to <see cref="WholeUnits"/> characters.
    /// A longer one is the owner's own specification and not what is being decided, so the question shows its beginning and says how long
    /// all of it is; the goal's tracker shows all of it.
    /// </summary>
    public static string Named(GoalId goal, GoalStarted started)
    {
        ArgumentNullException.ThrowIfNull(started);
        string id = TypedId.Format(goal);
        return started.Objective.Length <= WholeUnits
            ? id + ": " + started.Objective
            : string.Create(CultureInfo.InvariantCulture, $"{id}: {Start(started.Objective, WholeUnits)} … (the beginning of {started.Objective.Length:N0} characters; the goal's tracker shows all of it)");
    }

    /// <summary>
    /// The beginning of <paramref name="text"/>, at most <paramref name="most"/> units: cut after the last paragraph in its second half,
    /// else after the last sentence there, else at the last space there, else at <paramref name="most"/>, never inside a surrogate pair.
    /// </summary>
    public static string Start(string text, int most)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length <= most)
        {
            return text;
        }

        int least = most / 2;
        int paragraph = text.LastIndexOf("\n\n", most - 1, most - least, StringComparison.Ordinal);
        int cut = paragraph >= least ? paragraph : SentenceEnd(text, least, most);
        if (cut < least)
        {
            int space = text.LastIndexOfAny([' ', '\n', '\t'], most - 1, most - least);
            cut = space >= least ? space : most;
        }

        if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return text[..cut].TrimEnd();
    }

    /// <summary>The position just after the last sentence that ends between <paramref name="least"/> and <paramref name="most"/>, or -1.</summary>
    private static int SentenceEnd(string text, int least, int most)
    {
        for (int at = most - 1; at > least; at--)
        {
            if (text[at - 1] is '.' or '!' or '?' or ':' or ';' && char.IsWhiteSpace(text[at]))
            {
                return at;
            }
        }

        return -1;
    }
}
