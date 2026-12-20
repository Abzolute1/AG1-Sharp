using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>Finishing a local chat stream does not by itself mean the user received an answer.</summary>
public sealed class EmptyLocalReplyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ModelEvent[] Blank() =>
        [new ThinkingDelta("working"), new TextDelta(" \n"), new Usage(140, 24), new Stop(StopReason.EndTurn)];

    [Fact]
    public async Task After_an_inspection_one_empty_reply_can_continue_without_repeating_the_read()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")), Blank(),
            ModelScript.Call(("c2", "read", """{"path":"second.txt"}""")), ModelScript.Say("Both read."));
        bench.Tools.Files["notes.txt"] = "alpha\n";
        bench.Tools.Files["second.txt"] = "beta\n";
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Read both files.", Ct);

        Assert.Equal((TurnOutcome.EndTurn, 4, "Both read."), (result.Outcome, result.Requests, result.FinalText));
        Assert.Equal(2, bench.Tools.ToolCalls.Count);
        Assert.Equal(4, (await bench.EventsAsync(session.SessionId)).OfType<TurnModelResponded>().Count());
        string tail = Assert.IsType<TailMessage>(bench.Model.Requests[2].Messages[^1]).Text;
        Assert.Contains("without a visible reply", tail, StringComparison.Ordinal);
        Assert.DoesNotContain("without a visible reply", Assert.IsType<TailMessage>(bench.Model.Requests[3].Messages[^1]).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_second_empty_stop_fails_clearly_and_the_session_can_continue()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(Blank(), [new Stop(StopReason.EndTurn)], ModelScript.Say("Still here."));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Please reply.", Ct);

        Assert.Equal((TurnOutcome.Failed, 2), (result.Outcome, result.Requests));
        Assert.Equal(ErrorCodes.ProviderResponseMalformed, result.Error);
        Assert.Contains("without a visible reply", result.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal("Still here.", (await session.PromptAsync("Next turn.", Ct)).FinalText);
        Assert.Equal(3, bench.Model.Requests.Count);
    }

    [Fact]
    public async Task A_stop_with_no_work_or_thinking_reports_an_error_without_an_extra_request()
    {
        await using KernelBench bench = await KernelBench.CreateAsync([new Stop(StopReason.EndTurn)], ModelScript.Say("Unexpected."));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Please reply.", Ct);

        Assert.Equal((TurnOutcome.Failed, 1, ErrorCodes.ProviderResponseMalformed), (result.Outcome, result.Requests, result.Error));
        Assert.Single(bench.Model.Requests);
    }

    [Fact]
    public async Task No_automatic_continuation_after_a_failed_read()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", """{"path":"missing.txt"}""")), Blank(), ModelScript.Say("Unexpected."));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Find the note.", Ct);

        Assert.Equal((TurnOutcome.Failed, 2), (result.Outcome, result.Requests));
        Assert.Equal(ErrorCodes.ProviderResponseMalformed, result.Error);
        Assert.Single(bench.Tools.ToolCalls);
    }

    [Fact]
    public async Task An_explicit_refusal_after_a_continuation_ends_the_turn()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            Blank(), [new Stop(StopReason.Refusal)], ModelScript.Say("Unexpected."));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Please reply.", Ct);

        Assert.Equal((TurnOutcome.Refusal, 2), (result.Outcome, result.Requests));
        Assert.Equal(2, bench.Model.Requests.Count);
    }

    [Fact]
    public async Task No_automatic_continuation_after_a_change()
    {
        const string Write = """{"path":"one.txt","content":"saved","expectedSha256":"absent"}""";
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "write", Write)), Blank(), ModelScript.Say("Unexpected."));
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Save one file.", Ct);

        Assert.Equal((TurnOutcome.Failed, 2, "saved"), (result.Outcome, result.Requests, bench.Tools.Files["one.txt"]));
        Assert.Equal(ErrorCodes.ProviderResponseMalformed, result.Error);
    }

    [Fact]
    public async Task The_request_limit_applies_to_the_continuation()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(Blank(), ModelScript.Say("Unexpected."));
        bench.Options = bench.Options with { MaxRequestsPerTurn = 1 };
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Please reply.", Ct);

        Assert.Equal((TurnOutcome.RequestLimit, 1), (result.Outcome, result.Requests));
    }

    [Theory]
    [InlineData(StopReason.Refusal, TurnOutcome.Refusal)]
    [InlineData(StopReason.MaxTokens, TurnOutcome.MaxTokens)]
    public async Task Other_stops_are_never_reopened(StopReason stop, TurnOutcome expected)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            [new ThinkingDelta("working"), new Stop(stop)], ModelScript.Say("Unexpected."));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Please reply.", Ct);

        Assert.Equal((expected, 1), (result.Outcome, result.Requests));
    }

    [Fact]
    public async Task A_picture_without_text_is_a_reply()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            [new AnswerImage("model-image:1", Problem: "Display unavailable."), new Stop(StopReason.EndTurn)], ModelScript.Say("Unexpected."));
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("A picture.", Ct);

        Assert.Equal((TurnOutcome.EndTurn, 1), (result.Outcome, result.Requests));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task No_automatic_retry_outside_a_local_loopback_profile(bool local, bool loopback)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(Blank(), ModelScript.Say("Unexpected."));
        Uri address = loopback ? ProviderProfile.LocalDefault.BaseUrl : new Uri("https://models.example.invalid");
        ProviderProfile profile = ProviderProfile.LocalDefault with { Local = local, BaseUrl = address };
        bench.Options = bench.Options with { Provider = profile };
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Please reply.", Ct);

        Assert.Equal(1, result.Requests);
        Assert.Single(bench.Model.Requests);
    }
}
