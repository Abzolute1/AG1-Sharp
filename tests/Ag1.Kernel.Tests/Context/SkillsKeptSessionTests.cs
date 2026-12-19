using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Skills;
using Ag1.Kernel.Tests.Context.Compiler;
using Ag1.Kernel.Tests.Skills;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;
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
                var anchor = Assert.Single(compiled.Compiled.Parts!.Markers, static marker => marker.KeptSkills is not null);
                Assert.Equal(Projected.Encode(skills).Digest, anchor.KeptSkills);
                kept++;
            }
        }

        Assert.Equal(3, kept);
    }

    [Fact]
    public async Task A_skill_after_a_marker_is_replayed_from_the_journal_after_restart()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var skills = new ShelvedSkills().Add("release-notes", "---\nname: release-notes\ndescription: Writes release notes.\n---\nGroup commits by kind.\n" + new string('a', 800));
        await using KernelBench bench = await KernelBench.CreateAsync(
            [ModelScript.Call(("skill", "read", """{"path":"skill:release-notes"}""")),
                ModelScript.Say("Read."), .. Enumerable.Range(1, 15).Select(static _ => ModelScript.Say("Noted."))]);
        bench.Options = bench.Options with { Skills = skills.Shelf(), Context = new CompilerOptions(WindowTokens: 28_000) };
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Read the skill.", ct);
        for (int i = 1; i <= 15; i++)
        {
            await session.PromptAsync(Branches.Text(6_000, (char)('a' + i)), ct);
        }

        var sent = bench.Model.Requests.Select(ModelCodec.RequestDigest).ToArray();
        var events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<SkillLoaded>());
        var markers = events.OfType<ContextCompiled>().SelectMany(static compiled => compiled.Parts!.Markers).ToArray();
        Assert.Contains(markers, static marker => marker.KeptSkills is not null);
        await bench.CrashAndRestartAsync();
        var replayed = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, session.SessionId, ct);
        Assert.Equal(sent, replayed.Select(static request => ModelCodec.RequestDigest(request.Request!)));
    }

    private static void Round(ContextAssembler assembler, int at, string source, string output)
    {
        using JsonDocument arguments = JsonDocument.Parse($$"""{"path":"src/file{{at}}.txt"}""");
        assembler.AddAssistant(Turn, new AssistantMessage([new TextBlock("I will read it."), new ToolCallBlock($"call{at}", "read", arguments.RootElement.Clone())]));
        assembler.AddToolResult($"call{at}", new ToolResult(source, new OperationId((UInt128)(at + 1)), output, IsError: false) { Tool = "read", BudgetBytes = 56 * 1024 });
    }
}
