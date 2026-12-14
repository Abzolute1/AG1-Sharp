namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A server's own figures for one request (plan revision 75, C18), as the Host gave them: cumulative while it writes, the
/// latest once the response is stored.
/// </summary>
/// <param name="PromptTokens">The prompt tokens the server processed, not counting those read from its cache.</param>
/// <param name="PromptMicros">The time it took to process them, in microseconds.</param>
/// <param name="Generated">The tokens it generated.</param>
/// <param name="GeneratedMicros">The time it took to generate them, in microseconds.</param>
public sealed record ServerTiming(int PromptTokens, long PromptMicros, int Generated, long GeneratedMicros);
