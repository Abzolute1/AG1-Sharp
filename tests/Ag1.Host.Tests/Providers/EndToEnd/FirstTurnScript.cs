using Ag1.Contracts.Model;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Providers.EndToEnd;

/// <summary>
/// The P3 milestone's neutral script (design spec P3.1; plan revision 68, design notes C5
/// and C6), from which the committed <c>end-to-end/first-turn</c> fixtures of both protocols are written: a read, a
/// command, a write of <c>NOTES.md</c>, then the answer.
/// </summary>
internal static class FirstTurnScript
{
    /// <summary>The scenario's folder under <c>end-to-end</c>.</summary>
    public const string Name = "first-turn";

    /// <summary>What the turn writes to <c>NOTES.md</c>.</summary>
    public const string Notes = "# Notes\n\n- alpha\n- beta\n";

    /// <summary>The model's last words.</summary>
    public const string Answer = "Done: NOTES.md lists the notes.";

    /// <summary>The answers, one per request.</summary>
    public static IReadOnlyList<IReadOnlyList<ModelEvent>> Answers { get; } =
    [
        ModelScript.Call(("call_01", "read", """{"path":"notes.txt"}""")),
        ModelScript.Call(("call_02", "shell", """{"command":"Get-ChildItem -Name"}""")),
        ModelScript.Call(("call_03", "write", """{"path":"NOTES.md","content":"# Notes\n\n- alpha\n- beta\n","expectedSha256":"absent"}""")),
        ModelScript.Say(Answer),
    ];
}
