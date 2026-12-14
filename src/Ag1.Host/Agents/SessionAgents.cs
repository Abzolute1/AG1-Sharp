namespace Ag1.Host.Agents;

/// <summary>One session's agents settings.</summary>
/// <param name="Agents">Its own agents limit; null to follow the default of new sessions.</param>
/// <param name="Ultra">Whether its turns run as Ultra orchestrations; null for no.</param>
internal sealed record SessionAgents(int? Agents = null, bool? Ultra = null);
