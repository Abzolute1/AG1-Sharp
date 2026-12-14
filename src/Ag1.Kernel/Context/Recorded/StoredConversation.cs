namespace Ag1.Kernel.Context.Recorded;

/// <summary>The recorded part of a session's conversation, as the blob store holds it.</summary>
/// <param name="Messages">The recorded messages, in the order of their positions.</param>
/// <param name="Markers">The markers of the request that was compiled last.</param>
internal sealed record StoredConversation(IReadOnlyList<StoredMessage> Messages, IReadOnlyList<StoredMarker> Markers);
