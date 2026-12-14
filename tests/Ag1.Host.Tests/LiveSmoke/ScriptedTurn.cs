namespace Ag1.Host.Tests.LiveSmoke;

/// <summary>What the offline model sees of one request.</summary>
/// <param name="Role">Whose request: main, child or summary.</param>
/// <param name="Prompt">The turn's prompt: the last user text that is not the harness's state or a tool's result.</param>
/// <param name="Step">How many answers the turn has had before this request.</param>
/// <param name="Text">Every string of the messages, one per line: tool results, stubs, tails.</param>
/// <param name="Tools">The tools offered.</param>
/// <param name="First">The start of the conversation's first message, which names it.</param>
internal sealed record ScriptedTurn(string Role, string Prompt, int Step, string Text, IReadOnlyList<string> Tools, string First)
{
    /// <summary>Whether the prompt contains <paramref name="words"/>.</summary>
    public bool Asks(string words) => Prompt.Contains(words, StringComparison.Ordinal);
}
