using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Turns;
using Ag1.Providers.OpenAi;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>
/// The fixed cost of a request on a wire that keeps every harness state in place (2026-12-11): the live state is written there as what
/// changed since the state before it, about twenty tokens, and whole only when it is the first the request shows or the last whole one
/// stands more than <see cref="TailText.LocalWholeAfter"/> back. The compile counts it as that wire writes it, the body and the exact count
/// send it so, and a wire that sends only the live state counts it whole, as before.
/// </summary>
public sealed class LiveStateCountTests
{
    [Fact]
    public void Where_states_are_kept_the_fixed_cost_counts_the_live_state_as_the_wire_writes_it()
    {
        var simulation = new Simulation(Simulation.OptionsFor(131_072, 8_192, ProviderProtocol.OpenAiCompat));
        Assert.True(simulation.Options.Provider.KeepsHarnessStates);
        var forms = new List<string>();
        Run(simulation, compiled =>
        {
            ModelRequest request = compiled.Request;
            string written = ((TailMessage)TailText.InPlace(request.Messages, TailText.LocalWholeAfter)[^1]).Text;
            string whole = ((TailMessage)request.Messages[^1]).Text;
            forms.Add(string.Equals(written, whole, StringComparison.Ordinal) ? "whole" : "changes");

            // The compile, the body and the exact count agree on the live state, and F is the head and the state as written.
            Assert.Equal(written.Length, compiled.Result!.Stats.LiveUnits);
            Assert.Equal(written, (string?)JsonNode.Parse(OpenAiRequest.Body(request, simulation.Options.Provider))!["messages"]!.AsArray()[^1]!["content"]);
            Assert.EndsWith("\n" + written, ExactCount.Text(request, simulation.Options.Provider), StringComparison.Ordinal);
            Assert.Equal(Fixed(compiled, written.Length), compiled.Compiled.Compile!.FixedTokens);
        });

        // Whole first, then what changed; whole again after a prompt longer than the bound, then what changed again.
        Assert.Equal(["whole", "changes", "changes", "whole", "changes", "changes"], forms);
    }

    [Theory]
    [InlineData(ProviderProtocol.OpenAiCompat, ProviderProfile.KeepsStatesFromWindow - 1)]
    [InlineData(ProviderProtocol.OpenAiCompat, 0)]
    [InlineData(ProviderProtocol.Anthropic, 0)]
    public void Where_only_the_live_state_is_sent_the_fixed_cost_counts_it_whole_as_before(ProviderProtocol protocol, int window)
    {
        KernelOptions options = Simulation.OptionsFor(131_072, 8_192, protocol);
        ProviderProfile profile = window > 0 ? options.Provider with { ContextWindow = window }
            : protocol == ProviderProtocol.OpenAiCompat ? options.Provider with { Local = false, Private = false } : options.Provider;
        var simulation = new Simulation(options with { Provider = profile });
        Assert.False(profile.Protocol == ProviderProtocol.OpenAiCompat && profile.KeepsHarnessStates);
        Run(simulation, compiled =>
        {
            Assert.Null(compiled.Result!.Stats.LiveUnits);
            Assert.Equal(Fixed(compiled, ((TailMessage)compiled.Request.Messages[^1]).Text.Length), compiled.Compiled.Compile!.FixedTokens);
        });
    }

    /// <summary>Two turns of three requests each, the second opened by a prompt longer than the bound; <paramref name="check"/> sees each request.</summary>
    private static void Run(Simulation simulation, Action<CompiledContext> check)
    {
        for (int turn = 0; turn < 2; turn++)
        {
            simulation.Prompt(turn == 0 ? "Build the modules." : "Go on with this spec:\n" + new string('s', TailText.LocalWholeAfter + 1_000));
            for (int request = 0; request < 3; request++)
            {
                CompiledContext compiled = simulation.Compile(State((turn * 3) + request));
                check(compiled);
                simulation.Send(compiled);
                using JsonDocument read = JsonDocument.Parse("""{"path":"a.txt"}""");
                var call = new ToolCallBlock(string.Create(CultureInfo.InvariantCulture, $"c{turn}_{request}"), "read", read.RootElement.Clone());
                bool last = request == 2;
                simulation.Answer(new AssistantMessage(last ? [new TextBlock("Done.")] : [new TextBlock("Reading."), call]), last ? [] : [call], _ => ("alpha\n", false));
            }

            simulation.EndTurn();
        }
    }

    /// <summary>A state with a long list of which the first <paramref name="done"/> items are done.</summary>
    private static ContextTail State(int done) =>
        new(SessionMode.Interactive, Tainted: false, [], Todos: [.. Enumerable.Range(1, 40).Select(item => string.Create(CultureInfo.InvariantCulture, $"tdo_{item} [{(item <= done ? "done" : "open")}] write module {item} of the spec and its tests"))]);

    /// <summary>The fixed cost of <paramref name="compiled"/> with its live state <paramref name="units"/> long: the head as the assembler counts it, and the state.</summary>
    private static long Fixed(CompiledContext compiled, int units)
    {
        ModelRequest request = compiled.Request;
        int head = SystemPrompt.Text.Length + Encoding.UTF8.GetCharCount(ModelCodec.EncodeTools(request.Tools)) + (request.Instructions?.Length ?? 0);
        return (head + units + ContextBudget.UnitsPerToken - 1) / ContextBudget.UnitsPerToken;
    }
}
