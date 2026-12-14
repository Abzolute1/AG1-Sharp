namespace Ag1.Host.Tests.LiveSmoke;

/// <summary>What the offline model says or calls in one answer.</summary>
/// <param name="Text">Its text, when it calls nothing.</param>
/// <param name="Calls">Its tool calls, all in the one message.</param>
/// <param name="Think">Whether it opens with a signed thinking block.</param>
internal sealed record ScriptedReply(string Text, IReadOnlyList<(string Tool, string Arguments)> Calls, bool Think = true)
{
    /// <summary>A text answer.</summary>
    public static ScriptedReply Say(string text, bool think = true) => new(text, [], think);

    /// <summary>One or more tool calls.</summary>
    public static ScriptedReply Call(params (string Tool, string Arguments)[] calls) => new(string.Empty, calls);
}
