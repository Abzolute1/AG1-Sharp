using Ag1.Domain.Ids;

namespace Ag1.LiveSmoke;

/// <summary>What the scenarios share: the client, the guard and its transcript, and the granted temporary workspace.</summary>
/// <param name="Client">The owner client of the gate's Host.</param>
/// <param name="Guard">The guard every model request passes.</param>
/// <param name="Transcript">The run's transcript.</param>
/// <param name="Workspace">The granted workspace.</param>
/// <param name="WorkspaceRoot">Its folder.</param>
internal sealed record ScenarioContext(GateClient Client, WireGuard Guard, Transcript Transcript, WorkspaceId Workspace, string WorkspaceRoot);
