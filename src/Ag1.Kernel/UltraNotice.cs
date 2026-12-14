namespace Ag1.Kernel;

/// <summary>
/// Where an Ultra turn stands (parallel subagents of 2026-12-03), for whoever shows the session: one line of plain words per change,
/// so that the person sees one coherent account of the work and not the children's own noise. Not durable: the journal holds every
/// child, its part and its item.
/// </summary>
/// <param name="Phase">One of <see cref="UltraPhases"/>.</param>
/// <param name="Text">What happens now, in a sentence for a person.</param>
/// <param name="Agents">About how many subagents the turn uses in all, as now estimated.</param>
/// <param name="Limit">How many run at once at most.</param>
/// <param name="Item">The work item the line is about, from 1; null when it is about the turn.</param>
/// <param name="Verified">The items verified so far.</param>
/// <param name="Items">The items of the plan so far.</param>
public sealed record UltraNotice(string Phase, string Text, int Agents, int Limit, int? Item = null, int Verified = 0, int Items = 0);
