using Ag1.Contracts.Model;
using Ag1.Testing;
using Ag1.Testing.Models;
using Ag1.Testing.Providers;
using Ag1.Testing.Tools;

namespace Ag1.Scenarios.Tests.Providers.EndToEnd;

/// <summary>
/// Scenario S1's neutral script (design spec P4.7; plan revision 68, design notes C5
/// and C6), from which the committed <c>end-to-end/s1</c> fixtures of both protocols are written: S1's answers, with
/// fixed call ids, and the completion's evidence left to <see cref="EndToEndFixtures.Receipts"/>, filled from the
/// receipts the request names.
/// </summary>
internal static class S1Script
{
    /// <summary>The scenario's folder under <c>end-to-end</c>.</summary>
    public const string Name = "s1";

    /// <summary>The model's last words.</summary>
    public const string Answer = "Done: Add adds, and the tests pass.";

    private const string Fix = """{"path":"src/Calc.cs","content":"namespace App;\n\npublic static class Calc\n{\n    public static int Add(int a, int b) => a + b;\n}\n","expectedSha256":"HASH"}""";

    /// <summary>The answers, one per request.</summary>
    public static IReadOnlyList<IReadOnlyList<ModelEvent>> Answers { get; } = Build();

    private static IReadOnlyList<IReadOnlyList<ModelEvent>> Build()
    {
        string original = File.ReadAllText(RepositoryPaths.Fixture("workspaces", "p4-goal", "src", "Calc.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
        string evidence = "{\"summary\":\"All tests pass.\",\"evidence\":[" + EndToEndFixtures.Receipts + "]}";
        return
        [
            ModelScript.Call(("call_01", "write", """{"path":"plan.md","content":"planned","expectedSha256":"absent"}""")),
            ModelScript.Call(("call_02", "submit_plan", """{"op":"add","items":[{"text":"Fix Calc.Add","produces":["src/Calc.cs"],"verifier":"dotnet.test"}]}""")),
            ModelScript.Call(("call_03", "submit_plan", """{"op":"submit","title":"Make Add add"}""")),
            ModelScript.Call(("call_04", "write", Fix.Replace("HASH", ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(original)), StringComparison.Ordinal))),
            ModelScript.Call(("call_05", "check", """{"kind":"build","verifier":"dotnet"}""")),
            ModelScript.Call(("call_06", "check", """{"kind":"test","verifier":"dotnet"}""")),
            ModelScript.Call(("call_07", "todo", """{"op":"update","match_text":"S1: Fix Calc.Add","status":"done"}""")),

            // The placeholder is one delta, so that no stream splits it.
            [new ToolCallStart("call_08", "complete"), new ToolCallArgsDelta("call_08", evidence), new ToolCallEnd("call_08"), new Usage(Input: 100, Output: 20), new Stop(StopReason.ToolUse)],
            ModelScript.Say(Answer),
        ];
    }
}
