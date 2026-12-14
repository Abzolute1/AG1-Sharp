using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Providers;
using Ag1.Tools.Catalog;

namespace Ag1.Kernel.Tests.Providers;

/// <summary>
/// Tool input validation (design spec AC-5.05; plan revision 62, design notes C4): tool
/// input that is incomplete JSON or breaks its schema, as the Anthropic adapter passes it on, is answered with the typed
/// error <c>AG1-TOL-002</c> (the table's <c>INVALID_JSON</c>) and never reaches the executor; a call cut off by the
/// output limit is never run at all, and is answered with <c>AG1-TRN-001</c> (audit 2026-12-02 G5).
/// </summary>
public sealed class ToolInputTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("tool-invalid-json")]
    [InlineData("tool-wrong-schema")]
    public async Task Invalid_input_from_the_adapter_never_reaches_the_executor_and_the_model_is_told_why(string fixture)
    {
        (KernelBench bench, ScriptedEgress egress) = await AnthropicBench.CreateAsync(fixture, "text-simple");
        await using (bench)
        {
            SessionActor session = await bench.StartSessionAsync();

            TurnResult result = await session.PromptAsync("Read a.txt.", Ct);

            Assert.True(result.Error is null, $"the turn failed with {result.Error}");
            Assert.Equal((TurnOutcome.EndTurn, 2, "Hello."), (result.Outcome, result.Requests, result.FinalText));
            Assert.Empty(bench.Tools.ToolCalls);
            string next = Encoding.UTF8.GetString(egress.Sent[1].Body!.Value.Span);
            Assert.Contains("\"tool_use_id\":\"toolu_01\"", next, StringComparison.Ordinal);
            Assert.Contains("AG1-TOL-002", next, StringComparison.Ordinal);
            Assert.Contains("\"is_error\":true", next, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("tool-invalid-json")]
    [InlineData("tool-wrong-schema")]
    public async Task The_catalog_s_gate_refuses_what_the_adapter_assembled(string fixture)
    {
        ModelResponse response = ResponseReader.Read(await AnthropicBench.EventsAsync(fixture, Ct));
        ToolCallBlock call = Assert.Single(response.ToolCalls);

        Assert.False(ToolCatalog.CreateDefault().TryPrepare(call.Name, call.Arguments, out _, out ToolFailure? failure));
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, failure!.Code);
    }

    [Fact]
    public async Task Invalid_input_from_the_openai_compatible_adapter_never_reaches_the_executor_and_the_model_is_told_why()
    {
        // The same gate for the local profile (plan revision 63, design notes C3).
        (KernelBench bench, ScriptedEgress egress) = await OpenAiBench.CreateAsync("tool-invalid-json", "text-simple");
        await using (bench)
        {
            SessionActor session = await bench.StartSessionAsync();

            TurnResult result = await session.PromptAsync("Read a.txt.", Ct);

            Assert.True(result.Error is null, $"the turn failed with {result.Error}");
            Assert.Equal((TurnOutcome.EndTurn, 2, "Hello."), (result.Outcome, result.Requests, result.FinalText));
            Assert.Empty(bench.Tools.ToolCalls);
            string next = Encoding.UTF8.GetString(egress.Sent[1].Body!.Value.Span);
            Assert.Contains("\"tool_call_id\":\"call_1\"", next, StringComparison.Ordinal);
            Assert.Contains("AG1-TOL-002", next, StringComparison.Ordinal);
            Assert.Contains("\"arguments\":\"{}\"", next, StringComparison.Ordinal);
        }

        ModelResponse response = ResponseReader.Read(await OpenAiBench.EventsAsync("tool-invalid-json", Ct));
        ToolCallBlock call = Assert.Single(response.ToolCalls);
        Assert.False(ToolCatalog.CreateDefault().TryPrepare(call.Name, call.Arguments, out _, out ToolFailure? failure));
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, failure!.Code);
    }

    [Fact]
    public async Task A_call_cut_off_by_the_output_limit_is_never_run()
    {
        // Audit 2026-12-02 G5: the cut-off call is answered with what to do instead, and the turn goes on.
        (KernelBench bench, ScriptedEgress egress) = await AnthropicBench.CreateAsync("stop-max-tokens-with-call", "text-simple");
        await using (bench)
        {
            SessionActor session = await bench.StartSessionAsync();

            TurnResult result = await session.PromptAsync("Read a.txt.", Ct);

            Assert.Equal((TurnOutcome.EndTurn, 2, "Hello."), (result.Outcome, result.Requests, result.FinalText));
            Assert.Empty(bench.Tools.ToolCalls);
            string next = Encoding.UTF8.GetString(egress.Sent[1].Body!.Value.Span);
            Assert.Contains(ErrorCodes.ToolCallCutOff.Value, next, StringComparison.Ordinal);
            Assert.Contains("\"is_error\":true", next, StringComparison.Ordinal);
        }
    }
}
