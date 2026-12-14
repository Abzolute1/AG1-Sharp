namespace Ag1.Providers.Sse;

/// <summary>One dispatched server-sent event (P5.4 contract 4; plan revision 61, C4).</summary>
/// <param name="Event">The event's name; <c>message</c> when the stream gave none.</param>
/// <param name="Data">The data lines, joined with LF.</param>
/// <param name="Id">The last event id the stream set, if any.</param>
/// <param name="Retry">The reconnection time this event set, in milliseconds, if any.</param>
public sealed record SseEvent(string Event, string Data, string? Id = null, int? Retry = null);
