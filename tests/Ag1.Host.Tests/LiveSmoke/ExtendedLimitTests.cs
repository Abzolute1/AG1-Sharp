using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.LiveSmoke;
using Ag1.Providers.Anthropic;

namespace Ag1.Host.Tests.LiveSmoke;

/// <summary>
/// The extended run's limits: it starts only with <c>AG1S_LIVE=1</c>, <c>--extended</c> and an explicit budget of at most 300,000
/// weighted tokens; the default run keeps its own caps; the guard rails (model, effort, endpoint, no fallback) hold for its requests
/// and for the small-window profile; each scenario's cap stops that scenario alone; the budget's bound is not misled by a request of
/// another conversation in between; and what the gate reads from bodies and responses for the new verdicts.
/// </summary>
public sealed class ExtendedLimitTests
{
    private static readonly Func<string, string?> OptedIn = static name => string.Equals(name, GateLimits.OptInVariable, StringComparison.Ordinal) ? "1" : null;

    [Fact]
    public void The_extended_run_needs_the_opt_in_the_switch_and_an_explicit_budget_and_prints_its_ceiling_and_caps()
    {
        GateCommand without = GateStart.Parse(["--extended", "--budget", "300000"], static _ => null);
        GateCommand noBudget = GateStart.Parse(["--extended"], OptedIn);
        GateCommand run = GateStart.Parse(["--extended", "--budget", "300000"], OptedIn);

        Assert.Null(without.Settings);
        Assert.Contains("AG1S_LIVE=1", without.Refusal, StringComparison.Ordinal);
        Assert.Null(noBudget.Settings);
        Assert.Contains("--budget is required", noBudget.Refusal, StringComparison.Ordinal);
        Assert.Contains("proposed 300000, a ceiling of 3.0000 USD", noBudget.Refusal, StringComparison.Ordinal);
        Assert.Equal((true, 300_000L, GateLimits.ExtendedDefaultMaxRequests), (run.Settings!.Extended, run.Settings.Budget, run.Settings.MaxRequests));
        string plan = SmokeGate.Plan(run.Settings, GateRig.Live());
        Assert.Contains("hard ceiling 300,000 weighted tokens (3.0000 USD", plan, StringComparison.Ordinal);
        Assert.All(ExtendedPlan.Scenarios, one => Assert.Contains($"cap {one.Id}:", plan, StringComparison.Ordinal));
        Assert.Contains("context window of 36,000 tokens", plan, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--extended", "--budget", "300001")]
    [InlineData("--budget", "100001")]
    [InlineData("--budget", "150000")]
    [InlineData("--extended", "--budget", "300000", "--max-requests", "101")]
    [InlineData("--budget", "80000", "--max-requests", "21")]
    [InlineData("--extended", "--budget", "300000", "--model", "claude-opus-5-5")]
    [InlineData("--extended", "--budget", "300000", "--effort", "max")]
    [InlineData("--extended", "--budget", "300000", "--max-tokens", "8193")]
    public void A_budget_or_limit_past_its_runs_cap_or_another_model_or_effort_is_refused(params string[] args)
    {
        GateCommand command = GateStart.Parse(args, OptedIn);

        Assert.Null(command.Settings);
        Assert.False(string.IsNullOrEmpty(command.Refusal));
    }

    [Fact]
    public void The_extended_runs_requests_and_its_small_window_profile_pass_the_same_guard_rails()
    {
        GateSettings settings = GuardRailTests.Settings() with { Budget = 300_000, MaxRequests = 90, Extended = true };
        ProviderProfile small = GuardRails.Profile(settings, GateLimits.SmallWindowProfile, GateLimits.SmallWindow);
        EgressRequest request = AnthropicRequest.Build(new ModelRequest("system", [new UserMessage("hi")], [], 32_768, ModelEffort.None), small);
        byte[] fallback = """{"model":"claude-sonnet-5-5","max_tokens":100,"stream":true,"output_config":{"effort":"high"},"fallbacks":"default"}"""u8.ToArray();
        byte[] opus = """{"model":"claude-opus-5-5","max_tokens":100,"stream":true,"output_config":{"effort":"high"}}"""u8.ToArray();
        var other = new EgressRequest("POST", new Uri("https://api.anthropic.com/v1/messages/count_tokens"), [], [], request.Body!.Value, EgressScope.Of(small));

        Assert.Null(GuardRails.Check(settings));
        Assert.Null(GuardRails.Check(small, settings));
        Assert.Equal((GateLimits.SmallWindow, RefusalFallback.Off), (small.ContextWindow, small.RefusalFallback));
        Assert.Null(GuardRails.Check(request, RequestFacts.Parse(request.Body!.Value), settings));
        Assert.Contains("fallback", GuardRails.Check(request with { Body = fallback }, RequestFacts.Parse(fallback), settings), StringComparison.Ordinal);
        Assert.Contains("model", GuardRails.Check(request with { Body = opus }, RequestFacts.Parse(opus), settings), StringComparison.Ordinal);
        Assert.Contains("only POST", GuardRails.Check(other, RequestFacts.Parse(request.Body!.Value), settings), StringComparison.Ordinal);
        Assert.Contains("effort", GuardRails.Check(small with { Effort = "max" }, settings), StringComparison.Ordinal);
    }

    [Fact]
    public void A_scenarios_cap_stops_it_at_its_requests_or_its_tokens_and_remembers_why()
    {
        var requests = new ScenarioCap(2, 1_000_000);
        var tokens = new ScenarioCap(50, 1_000);

        Assert.Null(requests.TryOpen());
        Assert.Null(requests.TryOpen());
        Assert.Contains("it has made 2 requests", requests.TryOpen(), StringComparison.Ordinal);
        Assert.Null(tokens.TryOpen());
        tokens.Charge(999);
        Assert.Null(tokens.TryOpen());
        tokens.Charge(5);
        Assert.Contains("it has spent 1004 weighted tokens, its most is 1000", tokens.TryOpen(), StringComparison.Ordinal);
        Assert.Equal(tokens.Stop, tokens.TryOpen());
    }

    [Fact]
    public void A_request_of_another_conversation_in_between_does_not_make_the_next_one_look_new_to_the_budget()
    {
        var budget = new TokenBudget(1_000_000, 10);
        byte[] first = Encoding.UTF8.GetBytes(new string('a', 40_000));
        byte[] other = Encoding.UTF8.GetBytes(new string('b', 40_000));
        byte[] next = Encoding.UTF8.GetBytes(new string('a', 40_000) + "more");

        Assert.Null(budget.TryOpen(first, 100, out long reserved));
        budget.Close(first, 100, reserved, new UsageFigures(10, 50, 9_000, 0), complete: true, refusedBeforeGenerating: false);
        Assert.Null(budget.TryOpen(other, 100, out reserved));
        budget.Close(other, 100, reserved, new UsageFigures(10, 50, 9_000, 0), complete: true, refusedBeforeGenerating: false);

        Assert.Equal(9_010 + 50 + 4 + 100, budget.Reservation(next, 100));
    }

    [Fact]
    public void The_body_probe_reads_escaped_strings_the_last_messages_tail_and_a_summary_requests_reasons()
    {
        string body = """
            {"model":"claude-sonnet-5-5","tools":[{"name":"submit_summary"}],"system":"s","messages":[
              {"role":"user","content":[{"type":"text","text":"<todo> old </todo> the code 7Q4-MARLIN-93"}]},
              {"role":"assistant","content":[{"type":"text","text":"ok"}]},
              {"role":"user","content":[{"type":"text","text":"Compact. Your previous summary was rejected: it would not shorten the request."},{"type":"text","text":"<focus>objective: x</focus>"}]}]}
            """;

        (IReadOnlyList<string> tools, IReadOnlyList<string> found, IReadOnlyList<string> tail, string? rejection) = BodyProbe.Read(Encoding.UTF8.GetBytes(body), [new("fact", "7Q4-MARLIN-93"), new("absent", "nowhere")]);

        Assert.Equal(["submit_summary"], tools);
        Assert.Equal(RequestRoles.Summary, RequestRoles.Of(tools));
        Assert.Equal(["fact"], found);
        Assert.Equal(["focus"], tail);
        Assert.Equal("it would not shorten the request.", rejection);
        Assert.Equal(RequestRoles.Child, RequestRoles.Of(["read", "ls", "grep", "find", "repo", "shell"]));
        Assert.Equal(RequestRoles.Main, RequestRoles.Of(["read", "task", "edit"]));
    }

    [Fact]
    public void Reasoning_that_never_thinks_is_not_observable_and_names_the_thinking_tokens()
    {
        Exchange[] sent = [Request(1, thinking: 0, read: 0, written: 9_000, replayed: 0), Request(2, thinking: 0, read: 9_000, written: 300, replayed: 0)];
        var result = new TurnResultBody(default, TurnOutcome.EndTurn, 2, "8081", BlockedOnApproval: false);

        ScenarioResult flat = ReasoningScenario.Judge(result, sent, "port = 8081\n", capStop: null);
        ScenarioResult thought = ReasoningScenario.Judge(result, [Request(1, 40, 0, 9_000, 0), Request(2, 30, 9_000, 300, 1)], "port = 8081\n", capStop: null);

        Assert.Equal(Verdict.NotObservable, flat.Verdict);
        Assert.Contains("no thinking tokens in any request (0, 0)", flat.Reasons[0], StringComparison.Ordinal);
        Assert.Equal(Verdict.Pass, thought.Verdict);
    }

    private static Exchange Request(int index, long thinking, long read, long written, int replayed)
    {
        var exchange = new Exchange { Index = index, Scenario = "g", Conversation = "g" };
        exchange.Status = 200;
        exchange.ResponseModel = GateLimits.Model;
        exchange.Usage = new UsageFigures(10, 100, written, read);
        exchange.ThinkingTokens = thinking;
        exchange.ThinkingBlocksSent = replayed;
        exchange.TransformationsReported = true;
        return exchange;
    }
}
