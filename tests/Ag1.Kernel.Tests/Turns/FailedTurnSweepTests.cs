using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// The calls of the owner's turn of 2026-12-13 that ended failed after a write (a skill read, a refused to-do, a file a command made, a
/// write that expected it absent, a partial read, a write over it), in a tainted full-access session on a local model's window of 131,072
/// tokens, with reasoning, a server's counts, and ids the server reuses in every answer. Swept over histories of 20 to 56 reads at 0.9 and
/// 1.3 times the estimate, the guard's rewrite came at one request or another of the turn, after the last write
/// included; no run failed. These cases keep three of them.
/// </summary>
public sealed class FailedTurnSweepTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(26, 130)]
    [InlineData(28, 130)]
    [InlineData(36, 90)]
    public async Task The_write_sequence_ends_normally(int padding, int factor)
    {
        string film = Film();
        string write = "{\"path\":\"video-film/film/film.mjs\",\"content\":\"" + JsonEncodedText.Encode(film) + "\"}";
        (string, string, string)[] reads = [.. Enumerable.Range(1, padding).Select(static one => ("p" + one.ToString(CultureInfo.InvariantCulture), "read", $$"""{"path":"pad{{one}}.txt"}"""))];
        IReadOnlyList<ModelEvent>[] script =
        [
            ModelScript.Call([("s0", "read", """{"path":"skill:frontend-design"}"""), ("t0", "todo", """{"op":"add","text":"Copy the starter.","status":"done"}"""), .. reads]),
            ModelScript.Say("Read."),
            ModelScript.Call(("c1", "read", """{"path":"skill:code-to-video"}""")),
            ModelScript.Call(("c2", "todo", """{"op":"add","items":[{"id":"t1","text":"Copy"},{"id":"t2","text":"Read"}]}"""), ("c3", "shell", """{"command":"Test-Path x"}""")),
            ModelScript.Call(("c7", "shell", """{"command":"Copy-Item recipes\\title.mjs film\\film.mjs","cwd":"video-film"}""")),
            ModelScript.Call(("c8", "write", write)),
            ModelScript.Call(("c9", "read", """{"path":"video-film/film/film.mjs","limit":5}""")),
            ModelScript.Call(("c10", "write", write)),
            ModelScript.Say("Written."),
        ];
        var model = new ReactiveModel([.. script.Select(events => (Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>)(requests => Realistic(events, requests[^1], factor)))]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tokens = new Counter(factor);
        bench.Options = bench.Options with { MaxOutputTokens = 32_768, Context = bench.Options.Context with { WindowTokens = 131_072 }, Provider = Domain.Providers.ProviderProfile.LocalDefault with { ContextWindow = 131_072 }, Skills = new Skills.ShelvedSkills().Add("frontend-design", Skill("frontend-design")).Add("code-to-video", Skill("code-to-video")).Shelf() };
        for (int one = 1; one <= padding; one++)
        {
            bench.Tools.Files[$"pad{one}.txt"] = Pad(one, 4_000);
        }

        bench.Tools.Files["video-film/recipes/title.mjs"] = Pad(0, 6_000);
        bench.Tools.On("shell", call =>
        {
            bench.Tools.Files["video-film/film/film.mjs"] = bench.Tools.Files["video-film/recipes/title.mjs"];
            return ValueTask.FromResult(ScriptedToolHost.Succeeded(call, "{\"output\":\"\"}", EffectCertainty.Committed));
        });
        await bench.SetModeAsync(SessionMode.FullAccess);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult first = await session.PromptAsync("Read the pads.", Ct);
        Assert.True(first.Outcome == TurnOutcome.EndTurn, first.ErrorMessage);
        await bench.AppendToSessionAsync(session.SessionId, new SessionTainted("web_fetch"));
        TurnResult result = await session.PromptAsync("Make the film.", Ct);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        string seen = $"rebased {events.OfType<ContextRebased>().Count()}, compiled {string.Join(",", events.OfType<ContextCompiled>().Select(static c => c.Stats.EstimatedTokens + "/" + c.Stats.ExactTokens))}, failed {string.Join(",", events.OfType<OpFailed>().Select(static f => f.ErrorCode))}";

        Assert.True(result.Outcome == TurnOutcome.EndTurn, $"{padding}: {result.Outcome} {result.Error?.Value} {result.ErrorMessage} {seen}");
        Assert.Equal(film, bench.Tools.Files["video-film/film/film.mjs"]);
    }

    /// <summary>The scripted answer with reasoning and text before it and the input a server would count.</summary>
    private static IReadOnlyList<ModelEvent> Realistic(IReadOnlyList<ModelEvent> events, ModelRequest request, int factor)
    {
        long chars = request.System.Length + request.Messages.Sum(static message => message switch
        {
            ToolResultMessage result => result.Content.Length,
            UserMessage user => user.Text.Length,
            TailMessage tail => tail.Text.Length,
            AssistantMessage answer => answer.Blocks.Sum(static block => block switch { ToolCallBlock call => call.ArgumentsText.Length, TextBlock text => text.Text.Length, _ => 50 }),
            _ => 50,
        });
        int input = (int)(chars / 3 * factor / 100);
        List<string> ids = [.. events.OfType<ToolCallStart>().Select(static start => start.Id)];
        string Id(string id) => "call_" + ids.IndexOf(id).ToString(CultureInfo.InvariantCulture);
        return [new ThinkingDelta("Let me think about the next step."), new TextDelta("Next step:"), .. events.Select(one => one switch
        {
            Usage usage => new Usage(input, usage.Output + 500, CachedInput: input / 2, Reasoning: 10),
            ToolCallStart start => start with { Id = Id(start.Id) },
            ToolCallArgsDelta delta => delta with { Id = Id(delta.Id) },
            ToolCallEnd end => new ToolCallEnd(Id(end.Id)),
            _ => one,
        })];
    }

    private sealed class Counter(int factor) : Domain.Ports.ITokenCounter
    {
        public Task<int?> CountAsync(string text, Domain.Providers.ProviderProfile profile, CancellationToken cancellationToken) =>
            Task.FromResult<int?>(text.Length / 3 * factor / 100);
    }

    private static string Skill(string name) => $"---\nname: {name}\ndescription: Makes things with {name}.\n---\n" + Pad(9, 9_000);

    private static string Pad(int file, int chars)
    {
        var text = new StringBuilder();
        for (int line = 0; text.Length < chars; line++)
        {
            text.Append(CultureInfo.InvariantCulture, $"// line {line:D4} of part {file}: const a{line} = compute({line % 7}, 'the quick brown fox');\n");
        }

        return text.ToString();
    }

    private static string Film()
    {
        var text = new StringBuilder("// \"Wardrobe, assembled\" - a cabinet builds itself in 3D.\nimport { timeline } from './kit/index.mjs';\n\n");
        for (int index = 0; text.Length < 14_000; index++)
        {
            text.Append(CultureInfo.InvariantCulture, $"function part{index}(t) {{\n  const p = [0, {index}, 1];\n  return {{ x: Math.sin(t) * p[1], y: Math.cos(t) }};\n}}\n\n");
        }

        return text.ToString();
    }
}
