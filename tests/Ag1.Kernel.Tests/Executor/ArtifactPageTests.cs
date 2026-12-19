using System.Text.Json;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Executor.ArtifactScript;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>Fresh pages, partial lines, and repeated searches through the session’s artifacts.</summary>
public sealed class ArtifactPageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_page_of_dense_local_data_is_readable_on_its_first_request(bool numbered)
    {
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"notes.txt"}"""),
            _ => Call("artifact", """{"op":"list"}"""),
            requests => Call("artifact", numbered
                ? $$"""{"op":"read","id":"{{ReactiveModel.Ids(requests[^1], "art")[0]}}","lines":"1-240"}"""
                : $$"""{"op":"read","id":"{{ReactiveModel.Ids(requests[^1], "art")[0]}}","length":16384}"""),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Options = bench.Options with
        {
            Context = new CompilerOptions(16_384),
            MaxOutputTokens = 4_096,
            Provider = Domain.Providers.ProviderProfile.LocalDefault,
            CalibrateTokens = true,
        };
        bench.Tools.Files["notes.txt"] = string.Concat(Enumerable.Repeat("count=41268569879332574668879383762365701232345\n", 420));
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("look", Ct);

        Assert.Equal(4, model.Requests.Count);
        string page = Text(model, 3);
        Assert.Contains("count=412685698793325", page, StringComparison.Ordinal);
        Assert.Contains("next offset ", page, StringComparison.Ordinal);
        Assert.DoesNotContain("prior read evicted", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Searching_all_artifacts_again_does_not_count_the_previous_search_as_new_evidence()
    {
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"notes.txt"}"""),
            _ => Call("artifact", """{"op":"search","query":"the notes","limit":10}"""),
            _ => Call("artifact", """{"op":"search","query":"the notes","limit":11}"""),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.Files["notes.txt"] = Lines(400);
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("look", Ct);

        using JsonDocument first = Result(model, 2);
        using JsonDocument second = Result(model, 3);
        Assert.Equal(first.RootElement.GetProperty("matched").GetInt32(), second.RootElement.GetProperty("matched").GetInt32());
        string? source = first.RootElement.GetProperty("hits")[0].GetProperty("artifact").GetString();
        Assert.All(second.RootElement.GetProperty("hits").EnumerateArray(), hit => Assert.Equal(source, hit.GetProperty("artifact").GetString()));
    }

    [Fact]
    public async Task A_long_line_only_partly_shown_is_not_reported_as_the_end_or_skipped_by_a_continuation()
    {
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"notes.txt"}"""),
            _ => Call("artifact", """{"op":"list"}"""),
            requests => Call("artifact", $$"""{"op":"read","id":"{{ReactiveModel.Ids(requests[^1], "art")[0]}}","lines":"1-2"}"""),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Options = bench.Options with
        {
            Context = new CompilerOptions(16_384),
            MaxOutputTokens = 4_096,
            Provider = Domain.Providers.ProviderProfile.LocalDefault,
            CalibrateTokens = true,
        };
        bench.Tools.Files["notes.txt"] = new string('a', 21_000) + "\nsecond line\n";
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("look", Ct);

        string page = Text(model, 3);
        Assert.Contains("line continues at offset", page, StringComparison.Ordinal);
        Assert.DoesNotContain("next lines", page, StringComparison.Ordinal);
        Assert.DoesNotContain("the end", page, StringComparison.Ordinal);
    }
}
