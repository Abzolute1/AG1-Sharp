using Ag1.Domain.Containment;
using Ag1.Domain.Ids;

namespace Ag1.Host.Egress;

/// <summary>Which tool host asks: its session, its tier, and the connection whose request ids it uses.</summary>
/// <param name="Session">The session the tool host was started for.</param>
/// <param name="Tier">The tier it was started in.</param>
/// <param name="Connection">The connection itself; request ids are numbers of that connection only.</param>
internal sealed record EgressCaller(SessionId Session, ContainmentTier Tier, object Connection);
