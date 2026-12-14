using System.Text;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.LiveSmoke;
using Ag1.Providers.Anthropic;

namespace Ag1.Host.Tests.LiveSmoke;

/// <summary>
/// The live smoke gate's hard limits (design spec §10.5, the owner's approval of 2026-12-03): Claude Sonnet 5.5 at effort high and
/// nothing else, an explicit opt-in and budget, modest caps; checked on the command line, on the profile and on every request body.
/// </summary>
public sealed class GuardRailTests
{
    private static readonly Func<string, string?> OptedIn = static name => string.Equals(name, GateLimits.OptInVariable, StringComparison.Ordinal) ? "1" : null;

    [Fact]
    public void Without_the_opt_in_variable_the_gate_refuses_whatever_else_is_given()
    {
        (GateSettings? settings, string? refusal) = Split(GateStart.Parse(["--budget", "80000"], static _ => null));
        (GateSettings? other, string? wrongValue) = Split(GateStart.Parse(["--budget", "80000"], static name => string.Equals(name, GateLimits.OptInVariable, StringComparison.Ordinal) ? "yes" : null));

        Assert.Null(settings);
        Assert.Contains("AG1S_LIVE=1", refusal, StringComparison.Ordinal);
        Assert.Null(other);
        Assert.Contains("AG1S_LIVE=1", wrongValue, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_budget_the_gate_refuses_and_proposes_one()
    {
        (GateSettings? settings, string? refusal) = Split(GateStart.Parse([], OptedIn));

        Assert.Null(settings);
        Assert.Contains("--budget is required", refusal, StringComparison.Ordinal);
        Assert.Contains("80000", refusal, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--model", "claude-opus-5-5")]
    [InlineData("--model", "claude-fable-5-2")]
    [InlineData("--model", "claude-sonnet-5")]
    [InlineData("--model", "claude-sonnet-5-5-20261020")]
    [InlineData("--model", "CLAUDE-SONNET-5-5")]
    [InlineData("--effort", "xhigh")]
    [InlineData("--effort", "max")]
    [InlineData("--effort", "medium")]
    [InlineData("--effort", "High")]
    [InlineData("--budget", "100001")]
    [InlineData("--budget", "0")]
    [InlineData("--max-tokens", "8193")]
    [InlineData("--max-requests", "21")]
    public void Any_other_model_or_effort_or_a_cap_passed_is_refused(string option, string value)
    {
        string[] args = string.Equals(option, "--budget", StringComparison.Ordinal) ? [option, value] : ["--budget", "80000", option, value];

        (GateSettings? settings, string? refusal) = Split(GateStart.Parse(args, OptedIn));

        Assert.Null(settings);
        Assert.False(string.IsNullOrEmpty(refusal));
    }

    [Fact]
    public void The_proposed_run_is_taken_and_its_ceiling_is_eighty_cents()
    {
        GateCommand command = GateStart.Parse(["--budget", "80000"], OptedIn);
        (GateSettings? settings, string? refusal, GateMode mode) = (command.Settings, command.Refusal, command.Mode);

        Assert.Null(refusal);
        Assert.Equal(GateMode.Run, mode);
        Assert.Equal(new GateSettings(GateLimits.Model, GateLimits.Effort, 80_000, 14, 4_096, GateSettings.DefaultDataDirectory), settings);
        Assert.Equal(0.80m, GateLimits.CeilingUsd(80_000));
        Assert.Equal(1.00m, GateLimits.CeilingUsd(GateLimits.BudgetCap));
    }

    [Fact]
    public void An_unknown_or_repeated_argument_is_a_usage_error()
    {
        Assert.True(GateStart.Parse(["--budget", "1", "--budget", "2"], OptedIn).UsageError);
        Assert.True(GateStart.Parse(["--budget", "1", "--offline"], OptedIn).UsageError);
        Assert.True(GateStart.Parse(["--budget"], OptedIn).UsageError);
        Assert.True(GateStart.Parse(["--budget", "1", "--plan", "--check-key"], OptedIn).UsageError);
        Assert.True(GateStart.Parse(["--budget", "lots"], OptedIn).UsageError);
    }

    [Fact]
    public void The_plan_and_the_key_check_need_no_opt_in_and_still_hold_the_limits()
    {
        GateCommand plan = GateStart.Parse(["--budget", "80000", "--plan"], static _ => null);
        GateCommand check = GateStart.Parse(["--check-key"], static _ => null);
        GateCommand wrong = GateStart.Parse(["--plan", "--budget", "80000", "--model", "claude-opus-5-5"], static _ => null);

        Assert.Equal((GateMode.Plan, true), (plan.Mode, plan.Settings is not null));
        Assert.Equal((GateMode.CheckKey, true), (check.Mode, check.Settings is not null));
        Assert.Null(wrong.Settings);
        Assert.Equal(GateMode.ToolchainSid, GateStart.Parse(["--toolchain-sid"], static _ => null).Mode);
    }

    private static (GateSettings? Settings, string? Refusal) Split(GateCommand command) => (command.Settings, command.Refusal);

    [Fact]
    public void The_users_own_data_folder_is_refused()
    {
        string own = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AG1Sharp");

        Assert.Contains("user's own", GuardRails.Check(Settings() with { DataDirectory = own }), StringComparison.Ordinal);
    }

    [Fact]
    public void The_products_own_request_for_the_gates_profile_passes_and_carries_no_fallback()
    {
        GateSettings settings = Settings();
        ProviderProfile profile = GuardRails.Profile(settings);
        EgressRequest request = AnthropicRequest.Build(new ModelRequest("system", [new UserMessage("hi")], [], 32_768, ModelEffort.None), profile);
        RequestFacts facts = RequestFacts.Parse(request.Body!.Value);

        Assert.Null(GuardRails.Check(profile, settings));
        Assert.Null(GuardRails.Check(request, facts, settings));
        Assert.Equal((GateLimits.Model, GateLimits.Effort, 4_096L, false), (facts.Model, facts.Effort, facts.MaxTokens, facts.Fallbacks));
        Assert.DoesNotContain("server-side-fallback", request.Headers.Single(static header => string.Equals(header.Key, "anthropic-beta", StringComparison.Ordinal)).Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ModelEffort.Max, "effort")]
    [InlineData(ModelEffort.XHigh, "effort")]
    [InlineData(ModelEffort.Medium, "effort")]
    public void A_request_whose_effort_a_session_changed_is_refused_at_the_wire(ModelEffort effort, string named)
    {
        GateSettings settings = Settings();
        EgressRequest request = AnthropicRequest.Build(new ModelRequest("system", [new UserMessage("hi")], [], 1_000, effort), GuardRails.Profile(settings));

        Assert.Contains(named, GuardRails.Check(request, RequestFacts.Parse(request.Body!.Value), settings), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"model":"claude-opus-5-5","max_tokens":100,"stream":true,"output_config":{"effort":"high"}}""", "model")]
    [InlineData("""{"model":"claude-fable-5-2","max_tokens":100,"stream":true,"output_config":{"effort":"high"}}""", "model")]
    [InlineData("""{"model":"claude-sonnet-5-5","max_tokens":100,"stream":true}""", "effort")]
    [InlineData("""{"model":"claude-sonnet-5-5","max_tokens":100,"stream":true,"output_config":{"effort":"max"}}""", "effort")]
    [InlineData("""{"model":"claude-sonnet-5-5","max_tokens":4097,"stream":true,"output_config":{"effort":"high"}}""", "max_tokens")]
    [InlineData("""{"model":"claude-sonnet-5-5","stream":true,"output_config":{"effort":"high"}}""", "max_tokens")]
    [InlineData("""{"model":"claude-sonnet-5-5","max_tokens":100,"stream":true,"output_config":{"effort":"high"},"fallbacks":"default"}""", "fallback")]
    [InlineData("""{"model":"claude-sonnet-5-5","max_tokens":100,"output_config":{"effort":"high"}}""", "streamed")]
    public void A_body_outside_the_limits_is_refused_before_it_is_sent(string body, string named)
    {
        var request = new EgressRequest("POST", GuardRails.Endpoint, [], [], Encoding.UTF8.GetBytes(body), EgressScope.Of(GuardRails.Profile(Settings())));

        Assert.Contains(named, GuardRails.Check(request, RequestFacts.Parse(request.Body!.Value), Settings()), StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_messages_endpoint_is_reached()
    {
        byte[] body = """{"model":"claude-sonnet-5-5","max_tokens":100,"stream":true,"output_config":{"effort":"high"}}"""u8.ToArray();
        var other = new EgressRequest("POST", new Uri("https://api.anthropic.com/v1/messages/count_tokens"), [], [], body, EgressScope.Of(GuardRails.Profile(Settings())));

        Assert.Contains("only POST", GuardRails.Check(other, RequestFacts.Parse(body), Settings()), StringComparison.Ordinal);
    }

    [Fact]
    public void The_fault_of_scenario_e_changes_max_tokens_alone()
    {
        byte[] body = """{"model":"claude-sonnet-5-5","max_tokens":100,"stream":true,"output_config":{"effort":"high"}}"""u8.ToArray();

        Assert.Equal("""{"model":"claude-sonnet-5-5","max_tokens":-1,"stream":true,"output_config":{"effort":"high"}}""", Encoding.UTF8.GetString(WireGuard.WithMaxTokens(body, -1)));
    }

    internal static GateSettings Settings() => new(GateLimits.Model, GateLimits.Effort, 80_000, 14, 4_096, Path.Combine(Path.GetTempPath(), "ag1s-live-unused"));
}
