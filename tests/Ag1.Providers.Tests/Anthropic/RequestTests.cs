using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Providers.Anthropic;
using Ag1.Testing;

namespace Ag1.Providers.Tests.Anthropic;

/// <summary>
/// The Anthropic request (design spec P5.4 contracts 5 and 13, AC-5.02; plan revision 62,
/// design notes C2 and C3): ten scenarios serialise byte for byte to their golden bodies,
/// no body holds a forbidden member, the two breakpoints stand where contract 13 puts them with the tail after them,
/// and the head and history of one request are a byte prefix of the next one's.
/// </summary>
public sealed class RequestTests
{
    private const string System = "You are a careful engineer.";
    private const string Tail = "<harness-state>\nmode: interactive\n</harness-state>";
    private const string Marker = ",\"cache_control\":{\"type\":\"ephemeral\"}";

    private static readonly ToolDefinition Read = new("read", "Read a file.", Json("""{"type":"object","properties":{"path":{"type":"string"}},"required":["path"],"additionalProperties":false}"""));
    private static readonly ToolDefinition Ls = new("ls", "List a folder.", Json("""{"type":"object","properties":{}}"""));
    private static readonly string[] Forbidden = ["temperature", "top_p", "top_k", "budget_tokens", "tool_choice"];

    [Theory]
    [InlineData(ModelEffort.Low, null, "low")]
    [InlineData(ModelEffort.High, "low", "high")]
    [InlineData(ModelEffort.XHigh, null, "xhigh")]
    [InlineData(ModelEffort.Max, "medium", "max")]
    [InlineData(ModelEffort.None, "xhigh", "xhigh")]
    [InlineData(ModelEffort.None, null, null)]
    public void The_request_s_effort_and_then_the_profile_s_is_named_the_higher_levels_among_them(ModelEffort asked, string? profiled, string? named)
    {
        // Audit 2026-12-02, P11: the levels above high are sent as the API spells them.
        ProviderProfile profile = ProviderProfile.AnthropicDefault with { Effort = profiled };
        JsonElement body = Parse((new ModelRequest(System, [new UserMessage(Tail)], [], 4_096, asked), profile));

        Assert.Equal(named, body.TryGetProperty("output_config", out JsonElement config) ? config.GetProperty("effort").GetString() : null);
        Assert.Null(profile.Check());
    }

    private static Dictionary<string, (ModelRequest Request, ProviderProfile Profile)> Scenarios()
    {
        ProviderProfile profile = ProviderProfile.AnthropicDefault;
        static ModelRequest Of(IReadOnlyList<ToolDefinition> tools, ModelEffort effort, params ModelMessage[] messages) => new(System, messages, tools, 4_096, effort);
        return new(StringComparer.Ordinal)
        {
            ["text-only"] = (new ModelRequest(string.Empty, [new UserMessage(Tail)], [], 4_096, ModelEffort.None), profile),
            ["tools-and-history"] = (Of([Read, Ls], ModelEffort.None, new UserMessage("Read a.txt."), new AssistantMessage([new TextBlock("Which one?")]), new UserMessage(Tail)), profile),
            ["tool-round"] = (Of([Read], ModelEffort.None,
                new UserMessage("Read a.txt."),
                new AssistantMessage([new TextBlock("Reading."), new ToolCallBlock("toolu_01", "read", """{"path":"a.txt"}""")]),
                new ToolResultMessage("toolu_01", "<untrusted>one</untrusted>", IsError: false),
                new UserMessage(Tail)), profile),
            ["parallel-results"] = (Of([Read], ModelEffort.None,
                new UserMessage("Read both."),
                new AssistantMessage([new ToolCallBlock("toolu_01", "read", """{"path":"a.txt"}"""), new ToolCallBlock("toolu_02", "read", """{"path":"b.txt"}""")]),
                new ToolResultMessage("toolu_01", "one", IsError: false),
                new ToolResultMessage("toolu_02", "two", IsError: false),
                new UserMessage(Tail)), profile),
            ["thinking-signed"] = (Of([Read], ModelEffort.None,
                new UserMessage("Think, then answer."),
                new AssistantMessage([new ThinkingBlock("Look first.", "EqQBCgIYAhIM"), new ThinkingBlock("unsigned, from another protocol"), new TextBlock("Done.")]),
                new UserMessage("Again."),
                new AssistantMessage([new ThinkingBlock(string.Empty, "sig-omitted"), new TextBlock("Done again.")]),
                new UserMessage(Tail)), profile),
            ["opaque-and-invalid-input"] = (Of([Read], ModelEffort.None,
                new UserMessage("Go."),
                new AssistantMessage([new OpaqueBlock("""{"type":"redacted_thinking","data":"EmwKAhgB"}"""), new OpaqueBlock("not json"), new ToolCallBlock("toolu_01", "read", """{"path": "a.t""")]),
                new ToolResultMessage("toolu_01", "AG1-TOL-002: The arguments of 'read' are not valid.", IsError: true),
                new UserMessage(Tail)), profile),
            ["effort-from-request"] = (new ModelRequest(System, [new UserMessage("Hard one."), new UserMessage(Tail)], [Read], 200_000, ModelEffort.High), profile with { Effort = "low" }),
            ["effort-from-profile-no-fallback"] = (Of([], ModelEffort.None, new UserMessage("Easy one."), new UserMessage(Tail)), profile with { Effort = "medium", RefusalFallback = RefusalFallback.Off }),
            ["unicode-and-escapes"] = (Of([Read], ModelEffort.Low, new UserMessage("Grüße, 日本語 😀 \"quoted\" <tag> & back\\slash\nline"), new AssistantMessage([new TextBlock("Tab\there.")]), new UserMessage(Tail)), profile),
            ["tool-input-spelling"] = (Of([Read, Ls], ModelEffort.Medium,
                new UserMessage("List, then read."),
                new AssistantMessage([new ToolCallBlock("toolu_01", "ls", string.Empty), new ToolCallBlock("toolu_02", "read", "{ \"path\" : \"a.txt\" ,\n \"n\": 1.50 }")]),
                new ToolResultMessage("toolu_01", "a.txt", IsError: false),
                new ToolResultMessage("toolu_02", "one", IsError: false),
                new UserMessage(Tail)), profile),
        };
    }

    public static TheoryData<string> Names() => [.. Scenarios().Keys.Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Names))]
    public void Each_scenario_serialises_byte_for_byte_to_its_golden_body(string name)
    {
        (ModelRequest request, ProviderProfile profile) = Scenarios()[name];
        byte[] body = AnthropicRequest.Body(request, profile);
        string golden = RepositoryPaths.Fixture("providers", "anthropic", "requests", name + ".json");
        if (!File.Exists(golden) || !File.ReadAllBytes(golden).AsSpan().SequenceEqual(body))
        {
            // The body as it is, beside the test, to read and compare; never written into the repository.
            string actual = Path.Combine(AppContext.BaseDirectory, "actual-requests", name + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(actual)!);
            File.WriteAllBytes(actual, body);
            Assert.Fail($"The body of '{name}' differs from its golden file; it was written to {actual}.");
        }
    }

    [Fact]
    public void There_are_ten_scenarios_and_no_body_holds_a_forbidden_member_or_ends_with_an_answer()
    {
        Dictionary<string, (ModelRequest Request, ProviderProfile Profile)> scenarios = Scenarios();
        Assert.Equal(10, scenarios.Count);
        foreach ((string name, (ModelRequest request, ProviderProfile profile)) in scenarios)
        {
            using JsonDocument body = JsonDocument.Parse(AnthropicRequest.Body(request, profile));
            Assert.All(Forbidden, member => Assert.False(Holds(body.RootElement, member), $"{name} holds {member}"));
            Assert.Equal("user", body.RootElement.GetProperty("messages").EnumerateArray().Last().GetProperty("role").GetString());
            Assert.True(body.RootElement.GetProperty("stream").GetBoolean());
            Assert.Equal("adaptive", body.RootElement.GetProperty("thinking").GetProperty("type").GetString());
            Assert.Equal("drop_block", body.RootElement.GetProperty("thinking").GetProperty("block_binding").GetProperty("prefix_mismatch_behavior").GetString());
        }
    }

    [Fact]
    public void A_request_that_ends_with_an_answer_is_refused_before_anything_is_sent()
    {
        var prefill = new ModelRequest(System, [new UserMessage("Hi."), new AssistantMessage([new TextBlock("Sure, ")])], [], 100, ModelEffort.None);

        Ag1Exception refused = Assert.Throws<Ag1Exception>(() => AnthropicRequest.Build(prefill, ProviderProfile.AnthropicDefault));

        Assert.Equal(ErrorCodes.ProviderRequestInvalid, refused.Code);
    }

    [Fact]
    public void Two_breakpoints_stand_on_the_last_tool_and_the_history_s_last_block_and_the_tail_comes_after_them()
    {
        (ModelRequest request, ProviderProfile profile) = Scenarios()["tool-round"];
        using JsonDocument body = JsonDocument.Parse(AnthropicRequest.Body(request, profile));
        JsonElement root = body.RootElement;
        JsonElement last = root.GetProperty("messages").EnumerateArray().Last().GetProperty("content");

        Assert.Equal(2, Count(root, "cache_control"));
        Assert.True(root.GetProperty("tools").EnumerateArray().Last().TryGetProperty("cache_control", out _));
        Assert.Equal("tool_result", last[0].GetProperty("type").GetString());
        Assert.True(last[0].TryGetProperty("cache_control", out _));
        Assert.Equal(Tail, last[1].GetProperty("text").GetString());
        Assert.False(last[1].TryGetProperty("cache_control", out _));

        // No tools and no history: no breakpoint at all; history but no tools: one.
        Assert.Equal(0, Count(Parse(Scenarios()["text-only"]), "cache_control"));
        Assert.Equal(1, Count(Parse(Scenarios()["effort-from-profile-no-fallback"]), "cache_control"));

        // A breakpoint never lands on thinking or an opaque block: the last markable block before them takes it.
        var reasoningLast = new ModelRequest(System, [new UserMessage("Go."), new AssistantMessage([new TextBlock("Hm."), new ThinkingBlock("x", "sig")]), new UserMessage(Tail)], [], 100, ModelEffort.None);
        JsonElement answer = Parse((reasoningLast, ProviderProfile.AnthropicDefault)).GetProperty("messages")[1].GetProperty("content");
        Assert.True(answer[0].TryGetProperty("cache_control", out _));
        Assert.False(answer[1].TryGetProperty("cache_control", out _));
    }

    [Fact]
    public void Empty_text_and_blocks_that_cannot_be_sent_are_left_out_and_an_answer_with_nothing_left_goes_whole()
    {
        var request = new ModelRequest(
            System,
            [
                new UserMessage("Go."),
                new AssistantMessage([new TextBlock(string.Empty), new ToolCallBlock("toolu_01", "ls", "{}")]),
                new ToolResultMessage("toolu_01", "a.txt", IsError: false),
                new AssistantMessage([new TextBlock(string.Empty), new ThinkingBlock("unsigned"), new OpaqueBlock("[1]")]),
                new UserMessage(Tail),
            ],
            [Ls],
            100,
            ModelEffort.None);

        JsonElement messages = Parse((request, ProviderProfile.AnthropicDefault)).GetProperty("messages");

        // The empty answer is gone, so the result and the tail are one user message.
        Assert.Equal(["user", "assistant", "user"], messages.EnumerateArray().Select(static message => message.GetProperty("role").GetString()!), StringComparer.Ordinal);
        Assert.Equal(["tool_use"], messages[1].GetProperty("content").EnumerateArray().Select(static block => block.GetProperty("type").GetString()!), StringComparer.Ordinal);
        Assert.Equal(["tool_result", "text"], messages[2].GetProperty("content").EnumerateArray().Select(static block => block.GetProperty("type").GetString()!), StringComparer.Ordinal);
    }

    [Fact]
    public void One_request_s_head_and_history_are_a_byte_prefix_of_the_next_one_s_once_the_markers_are_taken_out()
    {
        ModelMessage[] first =
        [
            new UserMessage("Read a.txt."),
            new AssistantMessage([new ThinkingBlock("Plan.", "sig-1"), new ToolCallBlock("toolu_01", "read", """{"path":"a.txt"}""")]),
            new ToolResultMessage("toolu_01", "one", IsError: false),
        ];
        ModelMessage[] second = [.. first, new AssistantMessage([new TextBlock("It says one.")]), new UserMessage("Thanks.")];
        string one = Encoding.UTF8.GetString(AnthropicRequest.Body(new ModelRequest(System, [.. first, new UserMessage("TAIL-1")], [Read, Ls], 4_096, ModelEffort.None), ProviderProfile.AnthropicDefault)).Replace(Marker, string.Empty, StringComparison.Ordinal);
        string two = Encoding.UTF8.GetString(AnthropicRequest.Body(new ModelRequest(System, [.. second, new UserMessage("TAIL-2")], [Read, Ls], 4_096, ModelEffort.None), ProviderProfile.AnthropicDefault)).Replace(Marker, string.Empty, StringComparison.Ordinal);

        string headAndHistory = one[..one.IndexOf(",{\"type\":\"text\",\"text\":\"TAIL-1\"", StringComparison.Ordinal)];
        Assert.StartsWith(headAndHistory, two, StringComparison.Ordinal);
        Assert.DoesNotContain("TAIL-1", two, StringComparison.Ordinal);
    }

    [Fact]
    public void The_headers_name_the_version_the_betas_in_order_and_the_key_by_reference_only()
    {
        (ModelRequest request, _) = Scenarios()["tool-round"];
        EgressRequest standard = AnthropicRequest.Build(request, ProviderProfile.AnthropicDefault);
        EgressRequest off = AnthropicRequest.Build(request, ProviderProfile.AnthropicDefault with { RefusalFallback = RefusalFallback.Off, SecretRef = null, BaseUrl = new Uri("https://gateway.example.test/anthropic/") });

        Assert.Equal(("POST", "https://api.anthropic.com/v1/messages"), (standard.Method, standard.Uri.AbsoluteUri));
        Assert.Equal(
            [new("anthropic-version", "2026-10-21"), new("content-type", "application/json"), new("accept", "text/event-stream"), new("anthropic-beta", "server-side-fallback-2026-07-01,thinking-binding-controls-2026-08-01")],
            standard.Headers);
        Assert.Equal([new SecretHeader("x-api-key", "anthropic")], standard.SecretHeaders);
        Assert.Equal(["https://api.anthropic.com"], standard.Scope.Origins);
        Assert.False(standard.Scope.Local);
        Assert.Equal(AnthropicRequest.Body(request, ProviderProfile.AnthropicDefault), standard.Body!.Value.ToArray());

        Assert.Equal("https://gateway.example.test/anthropic/v1/messages", off.Uri.AbsoluteUri);
        Assert.Equal("thinking-binding-controls-2026-08-01", off.Headers.Single(static header => string.Equals(header.Key, "anthropic-beta", StringComparison.Ordinal)).Value);
        Assert.Empty(off.SecretHeaders);
    }

    [Fact]
    public void The_default_profile_is_the_vendor_s_default_model_with_its_limits_and_passes_its_checks()
    {
        ProviderProfile profile = ProviderProfile.AnthropicDefault;

        Assert.Equal(("anthropic", ProviderProtocol.Anthropic, "https://api.anthropic.com/", "claude-opus-5-5", 1_000_000, 128_000, "anthropic", false), (profile.Id, profile.Protocol, profile.BaseUrl.AbsoluteUri, profile.Model, profile.ContextWindow, profile.MaxOutputTokens, profile.SecretRef, profile.Local));
        Assert.Null(profile.Check());
        Assert.Equal(RefusalFallback.Default, profile.RefusalFallback);
    }

    private static JsonElement Parse((ModelRequest Request, ProviderProfile Profile) scenario)
    {
        using JsonDocument document = JsonDocument.Parse(AnthropicRequest.Body(scenario.Request, scenario.Profile));
        return document.RootElement.Clone();
    }

    private static bool Holds(JsonElement element, string member) => Count(element, member) > 0;

    private static int Count(JsonElement element, string member) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().Sum(property => (string.Equals(property.Name, member, StringComparison.Ordinal) ? 1 : 0) + Count(property.Value, member)),
        JsonValueKind.Array => element.EnumerateArray().Sum(item => Count(item, member)),
        _ => 0,
    };

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
