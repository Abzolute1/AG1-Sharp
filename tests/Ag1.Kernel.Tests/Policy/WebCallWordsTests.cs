using System.Text;
using Ag1.Contracts.Model;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Policy;

/// <summary>
/// The web tools in the Kernel (2026-12-03): the user's search choices the Host adds reach the tool host and never the policy or the
/// journal's record of what the model asked; and a web call that was not allowed is told to the model in plain words, with what the
/// user can change, never an internal reason.
/// </summary>
public sealed class WebCallWordsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_search_and_region_the_user_chose_go_to_the_tool_host_and_the_model_s_own_arguments_stay_as_they_were()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "web_search", """{"query":"qwen 4","provider":"x"}""")), ModelScript.Call(("c2", "web_search", """{"query":"qwen 4"}""")), ModelScript.Say("Done."));
        bench.Tools.Environment = bench.Tools.Environment with { Tiers = [.. bench.Tools.Environment.Tiers.Union([ContainmentTier.WriteNet])] };
        bench.Tools.On("web_search", static call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, "{}")));
        bench.HostAdded = static tool => tool is "web_search" ? [new("provider", "brave"), new("region", "no-no")] : [];
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("look it up", Ct);

        // The model may not name a provider: its call fails the schema and never reaches the tool host.
        string sent = Encoding.UTF8.GetString(Assert.Single(bench.Tools.ToolCalls).ArgsCanonical.Span);
        Assert.Equal("""{"provider":"brave","query":"qwen 4","region":"no-no"}""", sent);
        Assert.Contains("not valid", bench.Model.Requests[1].Messages.OfType<ToolResultMessage>().Last().Content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "error: The user chose not to allow this web request, so it was not made. Do not try it again unless the user asks.\n")]
    [InlineData(false, "error: This chat's access level asks before each web request, and nobody was there to answer, so it was not made. The user can choose Standard or Full access for this chat.\n")]
    public async Task A_web_call_that_was_not_allowed_is_told_in_plain_words(bool attended, string words)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "web_fetch", """{"url":"https://example.com/page"}""")), ModelScript.Say("Done."));
        bench.Tools.Environment = bench.Tools.Environment with { Tiers = [.. bench.Tools.Environment.Tiers.Union([ContainmentTier.WriteNet])] };
        bench.Presenter.Deny();
        bench.Presenter.IsAttached = attended;
        await bench.SetModeAsync(SessionMode.Interactive);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("read it", Ct);

        string result = bench.Model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content;
        Assert.Contains(words, result, StringComparison.Ordinal);
        Assert.DoesNotContain("AG1-", result, StringComparison.Ordinal);
        Assert.Empty(bench.Tools.ToolCalls);
    }
}
