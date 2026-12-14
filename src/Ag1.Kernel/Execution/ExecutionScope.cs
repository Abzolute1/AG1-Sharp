using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Execution;

/// <summary>
/// What is fixed for the operations of one turn (design spec P3.4 contract 6, <c>Admit</c>): the policy, what
/// the tool hosts can run, the approver, and the turn the operations belong to.
/// </summary>
/// <param name="Journal">The session's journal and record.</param>
/// <param name="Ports">The kernel's ports.</param>
/// <param name="Options">The kernel's settings.</param>
/// <param name="Presenter">Who is asked for approval.</param>
/// <param name="Policy">The policy in force for the turn.</param>
/// <param name="Environment">The tiers and interpreters available for the turn.</param>
/// <param name="TurnId">The turn.</param>
/// <param name="Watch">What the turn learns of a policy change after its admission (revision 19, S-P3-24).</param>
internal sealed record ExecutionScope(
    SessionJournal Journal,
    KernelPorts Ports,
    KernelOptions Options,
    IApprovalPresenter Presenter,
    PolicyDocument Policy,
    ToolHostEnvironment Environment,
    TurnId TurnId,
    PolicyWatch Watch)
{
    /// <summary>What the owner said when denying an operation of this turn, a plan's (2026-12-10), by the operation.</summary>
    public Dictionary<Domain.Ids.OperationId, string> OwnerSaid { get; } = [];

    /// <summary>The session's record.</summary>
    public SessionRecord Record => Journal.Record;

    /// <summary>
    /// The tools the turn's model is not shown: a call of one is refused with the reason and runs nothing (row D-P8-102). Fixed at the
    /// turn's admission, and changed once within it when the goal's plan is accepted in it (2026-12-11).
    /// </summary>
    public IReadOnlySet<string> Hidden { get; set; } = ShownTools.Nothing;

    /// <summary>The mode the turn's decisions use: the session's own, or the admitted policy's (revision 19, B-P3-07).</summary>
    public SessionMode Mode => ModeUnder(Policy);

    /// <summary>The mode under <paramref name="policy"/>: a session's own mode is kept for its life, whatever the policy's.</summary>
    public SessionMode ModeUnder(PolicyDocument policy) => Record.Mode ?? Record.InheritedMode ?? policy.Mode;

    private readonly List<InterpreterIdentity> _programs = [];

    private readonly Dictionary<TicketId, long> _issued = [];

    /// <summary>
    /// The environment as it stands now: the admitted one, with the verifier programs the Host pinned for the session
    /// during this turn (plan revision 45, R11), which later admissions include themselves.
    /// </summary>
    public ToolHostEnvironment CurrentEnvironment => _programs.Count == 0
        ? Environment
        : Environment with { Interpreters = [.. Environment.Interpreters.Where(known => !_programs.Any(added => string.Equals(added.Shell, known.Shell, StringComparison.Ordinal))), .. _programs] };

    /// <summary>Adds programs the Host pinned during the turn.</summary>
    public void AddPrograms(IEnumerable<InterpreterIdentity> programs) => _programs.AddRange(programs);

    /// <summary>Keeps the monotonic timestamp at which ticket <paramref name="ticket"/> was issued (audit 2026-12-02 K10).</summary>
    public void Issued(TicketId ticket, long stamp) => _issued[ticket] = stamp;

    /// <summary>
    /// The instant <paramref name="ticket"/> is judged at: its issue and the time elapsed since on the monotonic clock, for a ticket
    /// this scope issued; the wall clock for any other, as before.
    /// </summary>
    public DateTimeOffset TicketNow(AuthorityTicket ticket) =>
        _issued.Remove(ticket.Id, out long stamp) ? Tickets.Now(Ports.Time, ticket.IssuedUtc, stamp) : Ports.Time.GetUtcNow();

    /// <summary>The phase of the session's goal; <see cref="GoalPhase.None"/> without one (plan revision 43, G1).</summary>
    public GoalPhase Phase => Record.ActiveGoal?.Phase ?? GoalPhase.None;

    /// <summary>
    /// The phase the policy decides by: a planned goal is <see cref="GoalPhase.Planning"/> to fixed rule F-3, also
    /// while its plan waits for the user's answer (G3).
    /// </summary>
    public GoalPhase PolicyPhase => GoalMachine.IsPlanned(Phase) ? GoalPhase.Planning : Phase;

    /// <summary>
    /// The tier an operation of <paramref name="effect"/> runs in: while the goal is planned, the read-only tier for
    /// every tool (P4.4 contract 1, CAP-01, SI-02; plan revision 43, G3); otherwise as the tier selection says.
    /// </summary>
    public ContainmentTier TierFor(ToolEffect effect, ContainmentTier minTier)
    {
        ContainmentTier tier = GoalMachine.IsPlanned(Phase) ? ContainmentTier.ReadOnly : TierSelection.For(effect, minTier, Mode, Phase);

        // A capped turn runs no call above its cap (plan revision 52, T3): an explore subagent runs everything in T1.
        return tier > Options.MaxTier ? Options.MaxTier : tier;
    }
}
