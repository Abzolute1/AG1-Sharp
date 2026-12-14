using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// The second live campaign of 2026-12-04: notes whose words the model's tokenizer splits finely held twice the tokens the estimate gave
/// them. Seven were read in one answer and sent; seven more arrived in the next. Even after a summary the request was too large, and the
/// new results that set aside would have fixed it were not set aside, since in the estimate's units the request looked small enough: the
/// turn ended with <c>AG1-CTX-001</c>. The results that arrived are set aside by the measure the gate decides by.
/// </summary>
public sealed class UnderestimatedArrivalsTests
{
    private const int PerAnswer = 7;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task New_results_that_count_twice_their_estimate_are_set_aside_until_the_request_fits_and_the_turn_goes_on()
    {
        var model = new CompactingModel(
            static (_, _) => Summary(),
            _ => Reads(1, 2_000),
            requests => Reads(PerAnswer + 1, (int)(Estimate(requests[^1]) * 1.9)),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Options = bench.Options with { MaxOutputTokens = 32_768, Context = bench.Options.Context with { WindowTokens = 90_000 }, Provider = Domain.Providers.ProviderProfile.LocalDefault };
        // The server's tokenizer, which counts the notes at 1.9 times the estimate, as llama.cpp counted the campaign's notes.
        bench.Tokens = new Doubling();
        for (int one = 1; one <= 2 * PerAnswer; one++)
        {
            bench.Tools.Files[Name(one)] = Text(one, 21_000);
        }

        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Read the fourteen parts.", Ct);

        Assert.True(result.Outcome == TurnOutcome.EndTurn, result.ErrorMessage);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<CompactionActivated>());

        // The third request went out within the window by the server's count, with some of the second answer's reads set aside. Since row
        // D-P8-95 a request is sent with the output limit the window leaves it, at least the floor of 8,192: what is checked is that the count
        // and the limit sent fit the window, where it was the count and the whole ceiling of 32,768.
        ContextCompiled third = events.OfType<ContextCompiled>().Last();
        Assert.Equal(3, third.Request);
        Assert.InRange(third.Parts!.MaxOutputTokens, Kernel.Context.Compiler.WorkingMemory.OutputFloor, 32_768);
        Assert.True(third.Stats.ExactTokens is null || third.Stats.ExactTokens + third.Parts.MaxOutputTokens <= 90_000, $"the third request counted {third.Stats.ExactTokens} tokens and was sent with {third.Parts.MaxOutputTokens}");
        IReadOnlyList<ToolResultMessage> told = [.. model.Requests[^1].Messages.OfType<ToolResultMessage>().TakeLast(PerAnswer)];
        Assert.InRange(told.Count(static message => message.Content.Contains("artifact: art_", StringComparison.Ordinal)), 1, PerAnswer);
    }

    [Fact]
    public async Task Fourteen_reads_in_the_first_answer_that_count_twice_their_estimate_are_set_aside_by_the_server_s_count()
    {
        // The campaign's second run read all fourteen notes in its first answer, and the turn ended before a second request.
        (string Id, string Name, string Arguments)[] calls = [.. Enumerable.Range(1, 2 * PerAnswer).Select(static one => ("c" + one.ToString(CultureInfo.InvariantCulture), "read", $$"""{"path":"{{Name(one)}}"}"""))];
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(calls), ModelScript.Say("Done."));
        bench.Options = bench.Options with { MaxOutputTokens = 32_768, Context = bench.Options.Context with { WindowTokens = 90_000 }, Provider = Domain.Providers.ProviderProfile.LocalDefault };
        bench.Tokens = new Doubling();
        for (int one = 1; one <= 2 * PerAnswer; one++)
        {
            bench.Tools.Files[Name(one)] = Text(one, 12_000);
        }

        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Read the fourteen parts.", Ct);

        Assert.True(result.Outcome == TurnOutcome.EndTurn, result.ErrorMessage);
        ContextCompiled second = (await bench.EventsAsync(session.SessionId)).OfType<ContextCompiled>().Last();
        Assert.InRange(second.Parts!.MaxOutputTokens, Kernel.Context.Compiler.WorkingMemory.OutputFloor, 32_768);
        Assert.True(second.Stats.ExactTokens is null || second.Stats.ExactTokens + second.Parts.MaxOutputTokens <= 90_000, $"the second request counted {second.Stats.ExactTokens} tokens and was sent with {second.Parts.MaxOutputTokens}");
        Assert.InRange(bench.Model.Requests[1].ToolResults().Count(static message => message.Content.Contains("artifact: art_", StringComparison.Ordinal)), 1, (2 * PerAnswer) - 1);
    }

    /// <summary>The estimated tokens of a request as the bench's estimator counts them: a third of its characters.</summary>
    private static long Estimate(ModelRequest request) =>
        (request.System.Length + request.Messages.Sum(static message => message switch
        {
            ToolResultMessage result => result.Content.Length,
            UserMessage user => user.Text.Length,
            TailMessage tail => tail.Text.Length,
            _ => 200,
        })) / 3;

    private static IReadOnlyList<ModelEvent> Reads(int first, int input)
    {
        (string Id, string Name, string Arguments)[] calls = [.. Enumerable.Range(first, PerAnswer).Select(static one => ("c" + one.ToString(CultureInfo.InvariantCulture), "read", $$"""{"path":"{{Name(one)}}"}"""))];
        return [.. ModelScript.Call(calls).Select(one => one is Usage ? new Usage(input, 20) : one)];
    }

    private static IReadOnlyList<ModelEvent> Summary() =>
        ModelScript.Call(("s1", "submit_summary", "{\"objective\":\"Read the fourteen parts.\",\"currentState\":\"Seven parts read.\",\"nextSteps\":[\"Read the rest.\"],\"failedApproaches\":[],\"decisions\":[],\"openItems\":[],\"fileRefs\":[\"part1.txt\"],\"evidenceRefs\":[]}"));

    /// <summary>A model server's count: 1.9 times the bench's estimate of a third of the characters.</summary>
    private sealed class Doubling : Domain.Ports.ITokenCounter
    {
        public Task<int?> CountAsync(string text, Domain.Providers.ProviderProfile profile, CancellationToken cancellationToken) =>
            Task.FromResult<int?>((int)(text.Length / 3 * 1.9));
    }

    private static string Name(int one) => "part" + one.ToString(CultureInfo.InvariantCulture) + ".txt";

    private static string Text(int file, int bytes)
    {
        var text = new StringBuilder();
        for (int line = 0; text.Length < bytes; line++)
        {
            text.Append(CultureInfo.InvariantCulture, $"line {line:D4} of part {file}: units shipped: {line % 7}, the quick brown fox\n");
        }

        return text.ToString();
    }
}
