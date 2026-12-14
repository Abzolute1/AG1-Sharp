using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Skills;
using Ag1.Kernel.Tests.Context.Compiler;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing;
using Ag1.Tools.Catalog;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// A session that was given a skill goes on once the messages that held the skill are archived (the owner's failed turns of
/// 2026-12-13: "A projected message is not one of the session's forms"). The compiler then keeps the skill in view in a message of
/// its own; the compiler's own tests saw that message, and nothing had sent it through a session until a long film turn did.
/// </summary>
public sealed class SkillsKeptSessionTests
{
    private static readonly byte[] BoundaryKey = [.. Enumerable.Range(1, 32).Select(static value => (byte)value)];
    private static readonly TurnId Turn = new(7);
    private static readonly ContextTail Tail = new(SessionMode.Interactive, Tainted: false, []);

    [Fact]
    public void A_session_with_a_skill_is_compiled_and_sent_after_the_messages_that_held_the_skill_were_archived()
    {
        var record = new SessionRecord(new SessionId(1));
        var options = new KernelOptions(BoundaryKey) { Context = new CompilerOptions(WindowTokens: 40_000) };
        var assembler = new ContextAssembler(record, ToolCatalog.CreateDefault(), new SequentialIdSource(), options, cold: false);
        int call = 0;
        assembler.AddPrompt("First task.");
        Round(assembler, call++, SkillFrame.Source, Branches.SkillFrameOf("code-to-video", 3_000));
        for (int round = 0; round < 8; round++)
        {
            Round(assembler, call++, Envelope.ToolSource("read"), Branches.Text(6_000));
        }

        assembler.AddAssistant(Turn, new AssistantMessage([new TextBlock("The first task is done.")]));
        assembler.AddPrompt("Second task.");

        // Request after request, as a long turn makes them, until the skill stands in the compiler's own message; then two more.
        int kept = 0;
        for (int number = 1; number <= 40 && kept < 3; number++)
        {
            Round(assembler, call++, Envelope.ToolSource("read"), Branches.Text(6_000));
            assembler.Record(record, Turn);
            CompiledContext compiled = assembler.Compile(Tail, 8_192, ModelEffort.Medium, Turn, number);
            assembler.Send(compiled, record);
            if (compiled.Result!.SkillsKept is { } skills)
            {
                Assert.StartsWith(SkillPins.Lead, skills.Text, StringComparison.Ordinal);
                Assert.Contains(skills, compiled.Result.Projection);
                kept++;
            }
        }

        Assert.Equal(3, kept);
    }

    private static void Round(ContextAssembler assembler, int at, string source, string output)
    {
        using JsonDocument arguments = JsonDocument.Parse($$"""{"path":"src/file{{at}}.txt"}""");
        assembler.AddAssistant(Turn, new AssistantMessage([new TextBlock("I will read it."), new ToolCallBlock($"call{at}", "read", arguments.RootElement.Clone())]));
        assembler.AddToolResult($"call{at}", new ToolResult(source, new OperationId((UInt128)(at + 1)), output, IsError: false) { Tool = "read", BudgetBytes = 56 * 1024 });
    }
}
