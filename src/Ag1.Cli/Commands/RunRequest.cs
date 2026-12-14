namespace Ag1.Cli.Commands;

/// <summary>The options of <c>ag1s run</c>.</summary>
internal sealed record RunRequest(string Workspace, string? Prompt, string? PromptFile, string? Mode, string? Transcript, string? ApproveScript)
{
    /// <summary>The objective of the goal the run's first turn starts; null for a run without a goal (plan revision 43, G2).</summary>
    public string? Goal { get; init; }

    /// <summary>
    /// A file that holds the goal's objective, for one longer than a command line takes (row D-P8-119); null when the objective is given
    /// as <see cref="Goal"/> or there is no goal.
    /// </summary>
    public string? GoalFile { get; init; }

    /// <summary>The goal's acceptance criteria.</summary>
    public IReadOnlyList<string> Criteria { get; init; } = [];

    /// <summary>The goal's non-negotiable requirements, in the CLI's <c>id=verifier:text</c> form.</summary>
    public IReadOnlyList<string> Requirements { get; init; } = [];

    /// <summary>The files of the workspace that are the goal's specification (2026-12-10).</summary>
    public IReadOnlyList<string> Specs { get; init; } = [];

    /// <summary>Whether the goal is planned first.</summary>
    public bool PlanFirst { get; init; }

    /// <summary>Whether a plan-first goal's plan is accepted once it passes the harness's checks, without asking (2026-12-10).</summary>
    public bool PlanByRule { get; init; }

    /// <summary>Whether a large goal starts as given, without the offer to plan it first (2026-12-11).</summary>
    public bool NoPlanOffer { get; init; }

    /// <summary>Whether the goal may change what its verifiers protect.</summary>
    public bool AllowTestChanges { get; init; }

    /// <summary>
    /// Whether the goal is rigorous (2026-12-10): it also pins each active verifier's strength check, and completes only once its tests were
    /// shown to notice small changes of the code.
    /// </summary>
    public bool Rigorous { get; init; }

    /// <summary>Whether the goal has no limit on any budget (row D-P8-115); without it the Host's default rule for the model holds.</summary>
    public bool NoLimit { get; init; }

    /// <summary>Whether the session's turns run as Ultra orchestrations (parallel subagents of 2026-12-03).</summary>
    public bool Ultra { get; init; }

    /// <summary>The session's own agents limit; null to follow the default of new sessions.</summary>
    public int? Agents { get; init; }
    /// <summary>
    /// Whether the command returns once the turn has started, and the turn runs on without it (audit 2026-12-02, P7); the session
    /// stays open, and <c>ag1s session stop</c> stops the turn.
    /// </summary>
    public bool Detach { get; init; }
}
