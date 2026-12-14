namespace Ag1.Kernel.Subagents;

/// <summary>
/// What the Kernel itself says of a child it runs, beyond the <c>task</c> call's arguments (parallel subagents of 2026-12-03): its
/// part in an Ultra turn and its work item, which the journal records with its spawn, and whether it is a checker, whose tools
/// read and run the verifiers but change no file.
/// </summary>
/// <param name="Role">One of <see cref="Contracts.Events.SubagentRoles"/>; null outside an Ultra turn.</param>
/// <param name="Item">The plan's work item, from 1; null for a scout.</param>
/// <param name="Checker">Whether the child checks finished work rather than doing it.</param>
internal sealed record ChildOrder(string? Role, int? Item = null, bool Checker = false);
