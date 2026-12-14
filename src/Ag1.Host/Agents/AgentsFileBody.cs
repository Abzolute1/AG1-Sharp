namespace Ag1.Host.Agents;

/// <summary>
/// <c>agents.json</c> in the data folder (parallel subagents of 2026-12-03): the agents limit of new sessions, and each session's own
/// limit and Ultra switch. The Host alone writes it.
/// </summary>
/// <param name="Version">The format's version: 1.</param>
/// <param name="Agents">The agents limit of new sessions; null for the default of 4.</param>
/// <param name="Sessions">Each session's own settings, by the session's id.</param>
/// <param name="Ultra">True when new sessions whose model offers Ultra start with it on (2026-12-03); absent for off.</param>
/// <param name="Instructions">False when the owner turned the project's instructions off for every session (2026-12-10); absent for on.</param>
/// <param name="PlanOffer">False when the owner turned off the offer to plan a large goal first (2026-12-11); absent for on.</param>
/// <param name="OwnerMemory">False when the owner turned memories about them off (2026-12-12); absent for on.</param>
/// <param name="FolderMemory">False when the owner turned notes about folders off (2026-12-12); absent for on.</param>
/// <param name="ApprovalCards"><c>full</c> when the owner chose full approval cards (2026-12-13); absent for small, the default.</param>
internal sealed record AgentsFileBody(int Version, int? Agents = null, IReadOnlyDictionary<string, SessionAgents>? Sessions = null, bool? Ultra = null, bool? Instructions = null, bool? PlanOffer = null, bool? OwnerMemory = null, bool? FolderMemory = null, string? ApprovalCards = null)
{
    /// <summary>The only version there is.</summary>
    public const int CurrentVersion = 1;
}
