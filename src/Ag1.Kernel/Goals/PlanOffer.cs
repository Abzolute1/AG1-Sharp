using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// The harness's one suggestion of plan first (2026-12-11): when the owner starts a goal that is not plan first and is large by a measure
/// of the harness's own, the turn that would start it offers instead, as a decision card the harness makes without asking the model
/// (<c>offer.made</c> with origin <see cref="OfferOrigins.Harness"/>), "Plan first" or "Start now". The model never proposes it. Pressing
/// a reply, or sending its words exactly, starts the goal so; words of the owner's own go to the model as any message, and the goal does
/// not start. The goal waits in the journal, recorded with the offer (<see cref="OfferedGoal"/>), so its answer starts it after a restart
/// of the Host as before; a harness offer recorded without it starts nothing.
/// </summary>
/// <remarks>
/// Large means at least <see cref="LargeSpecLines"/> lines of specification files in all (about 24,000 characters, some 8,000 tokens by
/// the head's estimate: a sixth of a 48k window, more than a model drafts from in one answer), or at least <see cref="LargeTerms"/>
/// acceptance criteria and non-negotiable requirements together.
/// </remarks>
internal static class PlanOffer
{
    /// <summary>The lines of specification files from which a goal is large.</summary>
    public const int LargeSpecLines = 400;

    /// <summary>The acceptance criteria and requirements together from which a goal is large.</summary>
    public const int LargeTerms = 8;

    /// <summary>The reply that starts the goal plan first.</summary>
    public const string PlanFirst = "Plan first";

    /// <summary>The reply that starts the goal as it was given.</summary>
    public const string StartNow = "Start now";

    /// <summary>Whether a goal with <paramref name="specLines"/> lines of specification is large.</summary>
    public static bool Large(GoalSpec spec, int specLines) => specLines >= LargeSpecLines || spec.Criteria.Count + spec.RequiredProofs.Count >= LargeTerms;

    /// <summary>The offer for a large goal, every word the harness's.</summary>
    public static OfferMade Offer(TurnId turn, GoalSpec spec, int specLines)
    {
        string measure = specLines >= LargeSpecLines
            ? string.Create(CultureInfo.InvariantCulture, $"Its specification has {specLines} lines.")
            : string.Create(CultureInfo.InvariantCulture, $"It has {spec.Criteria.Count + spec.RequiredProofs.Count} criteria and requirements.");
        return new OfferMade(
            turn,
            "This goal is large: plan it first?",
            measure + " Plan first: the model reads it and drafts steps for you to accept before anything changes. Start now: it starts working at once.",
            [PlanFirst, StartNow],
            Origin: OfferOrigins.Harness,
            Goal: new OfferedGoal(spec.Objective, spec.Criteria, spec.AllowTestChanges, spec.EffectiveBudgets, spec.Requirements is { Count: > 0 } ? spec.Requirements : null, spec.Rigorous ? true : null, spec.Specs is { Count: > 0 } ? spec.Specs : null));
    }

    /// <summary>
    /// Runs before the model in the turn that would start <paramref name="spec"/>: for a large goal, records the offer with the goal that
    /// waits for its answer and ends the turn (<see cref="PlanOfferMadeException"/>); otherwise returns the specification files it read, for
    /// the goal's start to use.
    /// </summary>
    public static async Task<IReadOnlyList<GoalSpecFile>> OfferOrReadAsync(GoalSpec spec, ExecutionScope scope, OperationExecutor executor, CancellationToken cancellationToken)
    {
        IReadOnlyList<GoalSpecFile> files = spec.SpecFiles.Count == 0 ? [] : await new SpecFiles(scope, executor).RecordAsync(spec.SpecFiles, cancellationToken).ConfigureAwait(false);
        int lines = files.Sum(static file => file.Lines);
        if (!Large(spec, lines))
        {
            return files;
        }

        await scope.Journal.AppendAsync(Offer(scope.TurnId, spec, lines)).ConfigureAwait(false);
        throw new PlanOfferMadeException();
    }

    /// <summary>
    /// What the owner's message does to the goal the open harness offer waits on, which it answers either way: the goal to start, plan
    /// first or as given, with the reply it chose; null when no such goal waits or the owner wrote words of their own.
    /// </summary>
    public static (GoalSpec Spec, OfferPick Pick)? Answer(OfferRecord offers, string prompt, OfferPick? pick)
    {
        if (offers.Open is not { Origin: OfferOrigins.Harness, Goal: { } goal } open)
        {
            return null;
        }

        int choice = pick is { } pressed && pressed.TurnId == open.TurnId ? pressed.Choice : open.Choices.ToList().IndexOf(prompt.Trim());
        var spec = new GoalSpec(goal.Objective, goal.Criteria, GoalMode.Direct, goal.AllowTestChanges, goal.Budgets, goal.Requirements, goal.Rigorous == true, goal.Specs);
        return choice switch
        {
            0 => (spec with { Mode = GoalMode.PlanFirst }, new OfferPick(open.TurnId, 0)),
            1 => (spec, new OfferPick(open.TurnId, 1)),
            _ => null,
        };
    }
}
