namespace Ag1.Providers.Sse;

/// <summary>How an event stream ended (plan revision 61, C4).</summary>
public enum SseEnd
{
    /// <summary>Every line was taken and every event closed by its blank line.</summary>
    Complete = 0,

    /// <summary>An event, or a line, was left without its end; it was not dispatched.</summary>
    Truncated,
}
