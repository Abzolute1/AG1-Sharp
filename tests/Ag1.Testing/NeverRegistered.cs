using Ag1.Contracts.Events;

namespace Ag1.Testing;

/// <summary>
/// The one event type a test may rely on never being registered: it is in <see cref="EventTypes.ReservedFamily"/>,
/// which the registry refuses to register. A plausible name, such as one of a later phase's families, would stop
/// being unknown the day that family is built.
/// </summary>
public static class NeverRegistered
{
    /// <summary>The sentinel event type.</summary>
    public const string EventType = EventTypes.ReservedFamily + "never_registered";
}
