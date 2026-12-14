namespace Ag1.Host.Sessions;

/// <summary>The content of <c>session-labels.json</c>.</summary>
/// <param name="Version">1.</param>
/// <param name="Sessions">Each labelled session by its id.</param>
internal sealed record SessionLabelsFile(int Version, Dictionary<string, SessionLabel>? Sessions = null);
