using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Canonical;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules for a goal's start, its plans, the moves between execution and verification, and its abandonment
/// (design spec P4.4 contracts 1 and 16, §7.3.5 goal phase; plan revision 35, design notes
/// D1). A session has one goal at a time; every operation proposed under it is tagged with it; while it is planned an
/// operation runs in the read-only tier; a plan is accepted by the approval of its <c>submit_plan</c> operation and
/// grants nothing. The completion transaction is <see cref="CompletionRules"/>.
/// </summary>
internal static class GoalRules
{
    /// <summary>The tool whose operation submits a plan.</summary>
    public const string SubmitPlanTool = "submit_plan";

    /// <summary>
    /// The most UTF-16 units of the objective and the criteria together (row D-P8-119): what the goal's first turn can take as its prompt,
    /// as the Kernel checks it first. Before row D-P8-119 an objective had at most 2,000 and a criterion 600, so every older goal is within.
    /// The record that carries them is bounded by the journal's canonical form itself.
    /// </summary>
    public const int MaxText = 399_000;

    /// <summary>The most acceptance criteria.</summary>
    public const int MaxCriteria = 20;

    /// <summary>The most non-negotiable requirements a goal may pin.</summary>
    public const int MaxRequirements = 20;

    /// <summary>The most files a goal names as its specification (schema 16).</summary>
    public const int MaxSpecs = 8;

    /// <summary>The most verifiers a goal pins.</summary>
    public const int MaxVerifiers = 32;

    public static void Apply(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "The goal of");
        switch (payload)
        {
            case GoalStarted started:
                Start(started, session, context, tables);
                break;
            case GoalPlanSubmitted submitted:
                Submit(submitted, session, context, tables);
                break;
            case PlanAccepted accepted:
                Answer(accepted.GoalId, accepted.PlanId, accepted: true, reason: null, session, context, tables, accepted.ByRule == true);
                break;
            case PlanRejected rejected:
                Answer(rejected.GoalId, rejected.PlanId, accepted: false, rejected.Reason, session, context, tables);
                break;
            case GoalVerifying verifying:
                Move(Load(verifying.GoalId, session, tables), GoalPhase.Executing, GoalPhase.Verifying, context, tables);
                break;
            case GoalExecuting executing:
                Move(Load(executing.GoalId, session, tables), GoalPhase.Verifying, GoalPhase.Executing, context, tables);
                break;
            case GoalAbandoned abandoned:
                Abandon(abandoned, session, context, tables);
                break;
        }
    }

    /// <summary>
    /// Called for every proposed operation: an operation proposed under a goal is tagged with it, and while the goal
    /// is planned the operation names the read-only tier (contract 1, CAP-01).
    /// </summary>
    public static void OnProposed(OpProposed proposed, SessionRow session, JournalTables tables)
    {
        if (tables.Goals.Active(session.SessionId) is not { } goal)
        {
            return;
        }

        if (goal.Phase is GoalPhase.Planning or GoalPhase.PlanSubmitted && proposed.Tier != ContainmentTier.ReadOnly)
        {
            throw Reject.Precondition($"While goal {goal.GoalId} is being planned every operation runs in the read-only tier; {proposed.OperationId} names {proposed.Tier?.ToString() ?? "no tier"}.");
        }

        tables.Goals.Tag(proposed.OperationId, goal.GoalId);
    }

    /// <summary>The goal, which must be one of this session.</summary>
    public static GoalRow Load(GoalId goalId, SessionRow session, JournalTables tables) =>
        tables.Goals.Find(goalId) is { } goal && goal.SessionId == session.SessionId
            ? goal
            : throw Reject.NotFound($"Goal {goalId} of session {session.SessionId}");

    /// <summary>Moves the goal from <paramref name="from"/> to <paramref name="to"/>; any other phase is an illegal transition.</summary>
    public static GoalRow Move(GoalRow goal, GoalPhase from, GoalPhase to, in EventContext context, JournalTables tables)
    {
        if (goal.Phase != from)
        {
            throw new JournalException(ErrorCodes.IllegalTransition, $"Illegal transition: goal {goal.GoalId} is {goal.Phase}; only a goal that is {from} becomes {to}.");
        }

        bool ends = to is GoalPhase.Completed or GoalPhase.Abandoned;
        GoalRow moved = goal with { Phase = to, LastSeq = context.Seq, OutcomeSeq = ends ? context.Seq : goal.OutcomeSeq };
        tables.Goals.Write(moved);
        if (ends)
        {
            tables.Goals.SetSessionGoal(goal.SessionId, null);
        }

        return moved;
    }

    /// <summary>The ids of the verifiers a goal pinned at its start.</summary>
    public static List<string> PinnedIds(GoalRow goal) =>
        [.. JsonDocument.Parse(goal.Verifiers).RootElement.EnumerateArray().Select(static element => element.GetProperty("verifierId").GetString()!)];

    private static void Start(GoalStarted started, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (tables.Goals.Find(started.GoalId) is not null)
        {
            throw Reject.AlreadyExists($"Goal {started.GoalId}");
        }

        if (tables.Goals.Active(session.SessionId) is { } active)
        {
            throw Reject.Precondition($"Session {session.SessionId} pursues goal {active.GoalId}, which is {active.Phase}; a session has one goal at a time.");
        }

        RequireSpec(started);
        if (!context.Replaying && tables.Blobs.FindSize(started.BaselineManifest) is null)
        {
            throw Reject.NotFound($"The baseline manifest {started.BaselineManifest}");
        }

        // A verifier the workspace changed is pinned only with the owner's approval of exactly its definition (D9); the
        // goal that pins it pays for that approval, and an activation it does not pin leaves the batch refused.
        if (!context.Replaying)
        {
            foreach (PinnedVerifier verifier in started.Verifiers)
            {
                context.Batch.TryDischargeDecision(ApprovalSubjects.VerifierActivate, OwnerDecisionDigest.Activate(verifier.VerifierId, verifier.DefinitionDigest));
            }
        }

        GoalPhase phase = started.Mode == GoalMode.PlanFirst ? GoalPhase.Planning : GoalPhase.Executing;
        tables.Goals.Write(new GoalRow(
            started.GoalId, session.SessionId, phase, started.Mode, started.Objective, References.Canonical(started.Criteria), started.AllowTestChanges,
            started.Budgets, started.VerifierConfigDigest, Canonical(started.Verifiers), started.BaselineManifest, started.SourceRevision,
            context.OccurredUtc, StallReason: null, StallTriple: null, StallCount: 0, GuardBlocks: 0, context.Seq, OutcomeSeq: null, context.Seq));
        tables.Goals.SetSessionGoal(session.SessionId, started.GoalId);
        if (started.PlanByRule == true)
        {
            tables.PlanRevisions.AcceptByRule(started.GoalId);
        }
    }

    /// <summary>The id and the profile of the one verifier of kind review (2026-12-10).</summary>
    public const string ReviewVerifier = "review";

    private static void RequireSpec(GoalStarted started)
    {
        IReadOnlyList<GoalRequirement> requirements = started.Requirements ?? [];
        if (started.Objective.Length == 0
            || started.Criteria.Count > MaxCriteria
            || started.Criteria.Any(static criterion => criterion.Length == 0)
            || requirements.Count > MaxRequirements
            || requirements.Any(static requirement => !IsToken(requirement.Id) || requirement.Text.Length == 0 || !IsToken(requirement.VerifierId))
            || requirements.Select(static requirement => requirement.Id).Distinct(StringComparer.Ordinal).Count() != requirements.Count
            || requirements.Any(requirement => !started.Verifiers.Any(verifier => string.Equals(verifier.VerifierId, requirement.VerifierId, StringComparison.Ordinal)))
            || started.Objective.Length + started.Criteria.Sum(static criterion => (long)criterion.Length) + requirements.Sum(static requirement => (long)requirement.Id.Length + requirement.Text.Length + requirement.VerifierId.Length) > MaxText
            || started.Mode == GoalMode.None)
        {
            throw Reject.InvalidPayload($"A goal has an objective, at most {MaxCriteria} criteria and {MaxRequirements} non-negotiable requirements, each requirement with an id, text and pinned verifier, of at most {MaxText} UTF-16 units together, and a mode.");
        }

        RequireLimits(started.Budgets);
        IReadOnlyList<GoalSpecFile> specs = started.Specs ?? [];
        if (specs.Count > MaxSpecs
            || specs.Any(static spec => spec.Path.Length is 0 or > PlanRules.MaxPath || !PlanRules.IsHex(spec.Sha256) || spec.Lines < 1)
            || specs.Select(static spec => spec.Path).Distinct(StringComparer.Ordinal).Count() != specs.Count)
        {
            throw Reject.InvalidPayload($"A goal names at most {MaxSpecs} specification files, each once, each with a path, a digest of 64 hex digits and its lines.");
        }

        if (started.PlanByRule == true && started.Mode != GoalMode.PlanFirst)
        {
            throw Reject.InvalidPayload("Only a plan-first goal has its plan accepted by rule.");
        }

        if (started.Verifiers.Count > MaxVerifiers
            || started.Verifiers.Select(static verifier => verifier.VerifierId).Distinct(StringComparer.Ordinal).Count() != started.Verifiers.Count
            || started.Verifiers.Any(static verifier => verifier.Kind == VerifierKind.None || !IsToken(verifier.VerifierId) || !IsToken(verifier.Profile)))
        {
            throw Reject.InvalidPayload($"A goal pins at most {MaxVerifiers} verifiers, each once, each with an id, a profile and a kind.");
        }

        // Journal schema 15: a goal is rigorous or says nothing of it, and only a rigorous goal pins a strength check or a review; a review
        // is the one verifier of its kind, whose id and profile are its kind's word.
        if (started.Rigorous == false || (started.Rigorous != true && started.Verifiers.Any(static verifier => verifier.Kind is VerifierKind.Strength or VerifierKind.Review))
            || started.Verifiers.Any(static verifier => (verifier.Kind == VerifierKind.Review) != (string.Equals(verifier.VerifierId, ReviewVerifier, StringComparison.Ordinal) && string.Equals(verifier.Profile, ReviewVerifier, StringComparison.Ordinal))))
        {
            throw Reject.InvalidPayload($"A goal is marked rigorous only when it is, only a rigorous goal pins a strength check or a review, and a review is pinned as the verifier '{ReviewVerifier}' of the profile '{ReviewVerifier}'.");
        }
    }

    /// <summary>
    /// Each limit of a goal's budget is at least 1 (the owner, 2026-12-05, row D-P8-115): there is no highest limit any more, and a
    /// dimension at its type's largest value has none. The ledger's sums are of what was spent, which never comes near either.
    /// </summary>
    public static void RequireLimits(GoalBudgets budgets)
    {
        if (budgets.Tokens < 1 || budgets.WallClockMs < 1 || budgets.ToolCalls < 1 || budgets.ModelRequests < 1)
        {
            throw Reject.InvalidPayload($"Each limit of a goal's budget is at least 1; {budgets} is not.");
        }
    }

    private static void Submit(GoalPlanSubmitted submitted, SessionRow session, in EventContext context, JournalTables tables)
    {
        GoalRow goal = Load(submitted.GoalId, session, tables);
        if (tables.Plans.Find(submitted.PlanId) is not null)
        {
            throw Reject.AlreadyExists($"Plan {submitted.PlanId}");
        }

        OperationRow operation = OperationRules.Load(submitted.OperationId, session, tables);
        if (!string.Equals(operation.Kind, SubmitPlanTool, StringComparison.Ordinal)
            || operation.State is not (OperationState.Proposed or OperationState.AwaitingApproval)
            || tables.Goals.GoalOf(operation.OperationId) != goal.GoalId)
        {
            throw Reject.Precondition($"A plan is submitted by a submit_plan operation of the goal that waits for its answer; {operation.OperationId} is a {operation.Kind} operation, {operation.State}.");
        }

        if (!context.Replaying && tables.Blobs.FindSize(submitted.PlanDigest) is null)
        {
            throw Reject.NotFound($"The plan {submitted.PlanDigest}");
        }

        Move(goal, GoalPhase.Planning, GoalPhase.PlanSubmitted, context, tables);
        tables.Plans.Write(new PlanRow(submitted.PlanId, goal.GoalId, operation.OperationId, submitted.PlanDigest, PlanState.Submitted, null, context.Seq, null));
    }

    private static void Answer(GoalId goalId, PlanId planId, bool accepted, string? reason, SessionRow session, in EventContext context, JournalTables tables, bool byRule = false)
    {
        GoalRow goal = Load(goalId, session, tables);
        PlanRow plan = tables.Plans.Find(planId) is { } found && found.GoalId == goal.GoalId
            ? found
            : throw Reject.NotFound($"Plan {planId} of goal {goalId}");
        if (plan.State != PlanState.Submitted)
        {
            throw Reject.Precondition($"Plan {planId} is {plan.State}; a plan is answered once.");
        }

        // A plan is rejected once its operation was denied, or once its approval expired or was voided: either way it was
        // not accepted, and the goal goes back to planning, where nothing can change (plan revision 43, R5b).
        OperationState operation = tables.Operations.Find(plan.OperationId)!.State;
        if (byRule)
        {
            // Accepted by the rule the owner chose at the goal's start (schema 16): only such a goal's, only for an operation the policy
            // authorized without asking.
            if (!tables.PlanRevisions.ByRule(goal.GoalId) || operation is not (OperationState.Authorized or OperationState.Started or OperationState.Succeeded))
            {
                throw Reject.Precondition($"Plan {planId} is accepted by rule only for a goal whose owner chose that at its start, once its operation {plan.OperationId} was authorized.");
            }
        }
        else if (accepted ? !tables.Approvals.WasApproved(plan.OperationId) : operation is not (OperationState.Denied or OperationState.Expired or OperationState.Voided))
        {
            throw Reject.Precondition($"Plan {planId} is {(accepted ? "accepted only once the user approved" : "rejected only once the user denied")} its operation {plan.OperationId}, or once its approval expired or was voided.");
        }

        if (reason is { Length: 0 or > TaskStateRules.MaxText })
        {
            throw Reject.InvalidPayload($"A rejection's reason is 1 to {TaskStateRules.MaxText} UTF-16 units when it is given.");
        }

        Move(goal, GoalPhase.PlanSubmitted, accepted ? GoalPhase.Executing : GoalPhase.Planning, context, tables);
        tables.Plans.Write(plan with { State = accepted ? PlanState.Accepted : PlanState.Rejected, Reason = reason, DecidedSeq = context.Seq });
    }

    private static void Abandon(GoalAbandoned abandoned, SessionRow session, in EventContext context, JournalTables tables)
    {
        GoalRow goal = Load(abandoned.GoalId, session, tables);
        if (abandoned.Reason.Length is 0 or > TaskStateRules.MaxText)
        {
            throw Reject.InvalidPayload($"An abandonment's reason is 1 to {TaskStateRules.MaxText} UTF-16 units.");
        }

        if (goal.Phase == GoalPhase.ReviewRequired)
        {
            throw Reject.Precondition($"Goal {goal.GoalId} waits for the user's review; only the user accepts or returns it.");
        }

        Move(goal, goal.Phase is GoalPhase.Completed or GoalPhase.Abandoned ? GoalPhase.None : goal.Phase, GoalPhase.Abandoned, context, tables);
    }

    private static string Canonical(IReadOnlyList<PinnedVerifier> verifiers)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            foreach (PinnedVerifier verifier in verifiers)
            {
                writer.WriteStartObject();
                writer.WriteString("definitionDigest", verifier.DefinitionDigest.ToString());
                writer.WriteString("kind", verifier.Kind.ToString());
                writer.WriteString("profile", verifier.Profile);
                writer.WriteString("verifierId", verifier.VerifierId);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return Encoding.UTF8.GetString(CanonicalJson.Canonicalize(buffer.ToArray()));
    }

    private static bool IsToken(string text) =>
        text.Length is > 0 and <= VerifyRules.MaxVerifierId && text.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-' or '_');
}
