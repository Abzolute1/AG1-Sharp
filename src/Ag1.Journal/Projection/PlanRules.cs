using Ag1.Contracts.Events;
using Ag1.Domain.Policy;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// The rules of a plan's draft, revisions and step checks (journal schema 16, 2026-12-10). A draft changes only while its goal is
/// planned; an accepted plan is revised only while its goal works, one version at a time and always with a reason; a step's check is
/// recorded only for a shell operation of the goal whose accepted plan it is.
/// </summary>
internal static class PlanRules
{
    /// <summary>The most products a step's check records.</summary>
    public const int MaxProducts = 32;

    /// <summary>The longest step id.</summary>
    public const int MaxStepId = 64;

    /// <summary>The longest path a check records.</summary>
    public const int MaxPath = 1024;

    public static void Apply(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "The plan of");
        switch (payload)
        {
            case PlanDrafted drafted:
                Draft(drafted, session, tables);
                break;
            case PlanRevised revised:
                Revise(revised, session, context, tables);
                break;
            case PlanStepChecked checkedStep:
                Check(checkedStep, session, tables);
                break;
        }
    }

    private static void Draft(PlanDrafted drafted, SessionRow session, JournalTables tables)
    {
        GoalRow goal = GoalRules.Load(drafted.GoalId, session, tables);
        if (goal.Phase != GoalPhase.Planning)
        {
            throw Reject.Precondition($"A plan is drafted only while its goal is being planned; goal {goal.GoalId} is {goal.Phase}.");
        }

        RequirePlan(drafted.Plan);
    }

    private static void Revise(PlanRevised revised, SessionRow session, in EventContext context, JournalTables tables)
    {
        GoalRow goal = GoalRules.Load(revised.GoalId, session, tables);
        PlanRow plan = Accepted(revised.PlanId, goal, tables);
        if (goal.Phase is not (GoalPhase.Executing or GoalPhase.Verifying))
        {
            throw Reject.Precondition($"An accepted plan is revised only while its goal works; goal {goal.GoalId} is {goal.Phase}.");
        }

        int next = tables.PlanRevisions.Latest(plan.PlanId) + 1;
        if (revised.Version != next)
        {
            throw Reject.Precondition($"Plan {plan.PlanId} is at version {next - 1}; its next revision is version {next}, not {revised.Version}.");
        }

        if (revised.Reason.Length is 0 or > TaskStateRules.MaxText)
        {
            throw Reject.InvalidPayload($"A revision's reason is 1 to {TaskStateRules.MaxText} UTF-16 units.");
        }

        RequirePlan(revised.Plan);
        tables.PlanRevisions.Write(new PlanRevisionRow(plan.PlanId, revised.Version, Domain.Primitives.Sha256Digest.Compute(System.Text.Encoding.UTF8.GetBytes(revised.Plan)), revised.Reason, context.Seq));
    }

    private static void Check(PlanStepChecked checkedStep, SessionRow session, JournalTables tables)
    {
        GoalRow goal = GoalRules.Load(checkedStep.GoalId, session, tables);
        _ = Accepted(checkedStep.PlanId, goal, tables);
        OperationRow operation = OperationRules.Load(checkedStep.OperationId, session, tables);
        if (!string.Equals(operation.Kind, "shell", StringComparison.Ordinal) || tables.Goals.GoalOf(operation.OperationId) != goal.GoalId)
        {
            throw Reject.Precondition($"A step's check is a shell operation of goal {goal.GoalId}; {operation.OperationId} is a {operation.Kind} operation.");
        }

        if (checkedStep.Step.Length is 0 or > MaxStepId
            || checkedStep.Products.Count > MaxProducts
            || checkedStep.Products.Any(static product => product.Path.Length is 0 or > MaxPath || product.Sha256 is { } sha && !IsHex(sha)))
        {
            throw Reject.InvalidPayload($"A step's check names its step (1 to {MaxStepId} units) and at most {MaxProducts} products, each a path and a digest of 64 hex digits or none.");
        }
    }

    /// <summary>The goal's plan <paramref name="planId"/>, which must be accepted.</summary>
    private static PlanRow Accepted(Domain.Ids.PlanId planId, GoalRow goal, JournalTables tables) =>
        tables.Plans.Find(planId) is { State: PlanState.Accepted } plan && plan.GoalId == goal.GoalId
            ? plan
            : throw Reject.Precondition($"Plan {planId} is not an accepted plan of goal {goal.GoalId}.");

    /// <summary>The longest plan an event carries, in UTF-16 units.</summary>
    public const int MaxPlan = 256 * 1024;

    private static void RequirePlan(string plan)
    {
        if (plan.Length is < 2 or > MaxPlan || plan[0] != '{')
        {
            throw Reject.InvalidPayload($"A plan is a JSON object of at most {MaxPlan} UTF-16 units.");
        }
    }

    /// <summary>Whether <paramref name="text"/> is 64 lowercase hex digits.</summary>
    public static bool IsHex(string text) => text.Length == 64 && text.All(static c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');
}
