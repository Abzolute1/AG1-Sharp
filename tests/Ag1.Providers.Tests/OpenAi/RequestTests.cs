using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Providers.OpenAi;
using Ag1.Testing;

namespace Ag1.Providers.Tests.OpenAi;

/// <summary>
/// The OpenAI-compatible request (design spec P5.4 contracts 6, 7 and 13, AC-5.02; plan revision 63,
/// design notes C2): ten scenarios serialise byte for byte to their golden bodies, no body
/// holds a member outside contract 6 or any reasoning, the local profile asks the server to reuse its prefix, and with
/// the tail taken out one request's head and history are a byte prefix of the next one's.
/// </summary>
public sealed class RequestTests
{
    private const string System = "You are a careful engineer.";
    private const string Tail = "<harness-state>\nmode: interactive\n</harness-state>";

    private static readonly ToolDefinition Read = new("read", "Read a file.", Json("""{"type":"object","properties":{"path":{"type":"string"}},"required":["path"],"additionalProperties":false}"""));
    private static readonly ToolDefinition Ls = new("ls", "List a folder.", Json("""{"type":"object","properties":{}}"""));
    private static readonly ProviderProfile Local = ProviderProfile.LocalDefault;
    private static readonly ProviderProfile Hosted = new("hosted", ProviderProtocol.OpenAiCompat, new Uri("https://models.example.test"), "qwen3.6-35b-a3b", 262_144, 32_768, SecretRef: "hosted");
    private static readonly string[] Members = ["model", "tools", "messages", "stream", "stream_options", "max_tokens", "max_completion_tokens", "cache_prompt", "timings_per_token", "return_progress"];
    private static readonly string[] Forbidden = ["temperature", "top_p", "top_k", "seed", "n", "tool_choice", "parallel_tool_calls", "reasoning_effort", "reasoning_content", "thinking", "signature", "effort"];

    [Fact]
    public void Only_an_explicit_image_request_requires_one_function_call()
    {
        var image = Read with { Name = "generate_image" };
        var request = new ModelRequest(System, [new UserMessage("Draw a cow")], [Ls], 1000, ModelEffort.None);
        using JsonDocument body = JsonDocument.Parse(OpenAiRequest.Body(request.WithRequiredFunction(image), Local));
        Assert.Equal("required", body.RootElement.GetProperty("tool_choice").GetString());
        Assert.False(body.RootElement.GetProperty("parallel_tool_calls").GetBoolean());
        Assert.Equal(1, body.RootElement.GetProperty("tools").GetArrayLength());
        Assert.Equal(image.Name, body.RootElement.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString());
        Assert.DoesNotContain("tool_choice", Encoding.UTF8.GetString(OpenAiRequest.Body(request, Local)), StringComparison.Ordinal);
    }

    private static Dictionary<string, (ModelRequest Request, ProviderProfile Profile)> Scenarios()
    {
        static ModelRequest Of(IReadOnlyList<ToolDefinition> tools, params ModelMessage[] messages) => new(System, messages, tools, 4_096, ModelEffort.None);
        return new(StringComparer.Ordinal)
        {
            ["text-only"] = (new ModelRequest(string.Empty, [new UserMessage(Tail)], [], 4_096, ModelEffort.None), Local),
            ["tools-and-history"] = (Of([Read, Ls], new UserMessage("Read a.txt."), new AssistantMessage([new TextBlock("Which one?")]), new UserMessage(Tail)), Hosted),
            ["tool-round"] = (Of([Read],
                new UserMessage("Read a.txt."),
                new AssistantMessage([new TextBlock("Reading."), new ToolCallBlock("call_1", "read", """{"path":"a.txt"}""")]),
                new ToolResultMessage("call_1", "<untrusted>one</untrusted>", IsError: false),
                new UserMessage(Tail)), Local),
            ["parallel-results"] = (Of([Read],
                new UserMessage("Read both."),
                new AssistantMessage([new ToolCallBlock("call_1", "read", """{"path":"a.txt"}"""), new ToolCallBlock("call_2", "read", """{"path":"b.txt"}""")]),
                new ToolResultMessage("call_1", "one", IsError: false),
                new ToolResultMessage("call_2", "AG1-TOL-003: b.txt was not found.", IsError: true),
                new UserMessage(Tail)), Local),
            ["reasoning-not-sent"] = (Of([Read],
                new UserMessage("Think, then answer."),
                new AssistantMessage([new ThinkingBlock("Look first."), new TextBlock("Done. "), new ThinkingBlock("Signed, from Anthropic.", "EqQBCgIYAhIM"), new OpaqueBlock("""{"type":"redacted_thinking","data":"EmwKAhgB"}"""), new TextBlock("Really.")]),
                new UserMessage(Tail)), Local),
            ["call-input-not-object"] = (Of([Read, Ls],
                new UserMessage("Go."),
                new AssistantMessage([new ToolCallBlock("call_1", "ls", string.Empty), new ToolCallBlock("call_2", "read", """{"path": "a.t"""), new ToolCallBlock("call_3", "ls", "[1]"), new ToolCallBlock("call_4", "read", "{ \"path\" : \"a.txt\" ,\n \"n\": 1.50 }")]),
                new ToolResultMessage("call_1", "a.txt", IsError: false),
                new ToolResultMessage("call_2", "AG1-TOL-002: The arguments of 'read' are not valid.", IsError: true),
                new ToolResultMessage("call_3", "a.txt", IsError: false),
                new ToolResultMessage("call_4", "one", IsError: false),
                new UserMessage(Tail)), Local),
            ["max-completion-tokens"] = (new ModelRequest(System, [new UserMessage("Long one."), new UserMessage(Tail)], [Read], 200_000, ModelEffort.None), Hosted with { MaxTokensField = MaxTokensField.MaxCompletionTokens }),
            ["effort-not-sent"] = (new ModelRequest(System, [new UserMessage("Hard one."), new UserMessage(Tail)], [], 4_096, ModelEffort.High), Hosted with { Effort = "high" }),
            ["unicode-and-escapes"] = (Of([Read], new UserMessage("Grüße, 日本語 😀 \"quoted\" <tag> & back\\slash\nline"), new AssistantMessage([new TextBlock("Tab\there.")]), new UserMessage(Tail)), Local),
            ["answers-without-text"] = (Of([Ls],
                new UserMessage("Go."),
                new AssistantMessage([new ThinkingBlock("Only reasoning.")]),
                new UserMessage("Go on."),
                new AssistantMessage([new TextBlock(string.Empty), new ToolCallBlock("call_1", "ls", "{}")]),
                new ToolResultMessage("call_1", "a.txt", IsError: false),
                new UserMessage(Tail)), Local),
        };
    }

    public static TheoryData<string> Names() => [.. Scenarios().Keys.Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Names))]
    public void Each_scenario_serialises_byte_for_byte_to_its_golden_body(string name)
    {
        (ModelRequest request, ProviderProfile profile) = Scenarios()[name];
        byte[] body = OpenAiRequest.Body(request, profile);
        string golden = RepositoryPaths.Fixture("providers", "openai", "requests", name + ".json");
        if (!File.Exists(golden) || !File.ReadAllBytes(golden).AsSpan().SequenceEqual(body))
        {
            // The body as it is, beside the test, to read and compare; never written into the repository.
            string actual = Path.Combine(AppContext.BaseDirectory, "actual-requests", "openai", name + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(actual)!);
            File.WriteAllBytes(actual, body);
            Assert.Fail($"The body of '{name}' differs from its golden file; it was written to {actual}.");
        }
    }

    [Fact]
    public void There_are_ten_scenarios_and_each_body_holds_only_contract_6_s_members_and_ends_with_the_tail()
    {
        Dictionary<string, (ModelRequest Request, ProviderProfile Profile)> scenarios = Scenarios();
        Assert.Equal(10, scenarios.Count);
        foreach ((string name, (ModelRequest request, ProviderProfile profile)) in scenarios)
        {
            using JsonDocument body = JsonDocument.Parse(OpenAiRequest.Body(request, profile));
            JsonElement root = body.RootElement;
            Assert.All(root.EnumerateObject(), member => Assert.Contains(member.Name, Members, StringComparer.Ordinal));
            Assert.All(Forbidden, member => Assert.False(Count(root, member) > 0, $"{name} holds {member}"));
            JsonElement last = root.GetProperty("messages").EnumerateArray().Last();
            Assert.Equal(("user", Tail), (last.GetProperty("role").GetString(), last.GetProperty("content").GetString()));
            Assert.True(root.GetProperty("stream").GetBoolean());
            Assert.True(root.GetProperty("stream_options").GetProperty("include_usage").GetBoolean());
            Assert.Equal(profile.Local, root.TryGetProperty("cache_prompt", out JsonElement cache) && cache.GetBoolean());
            Assert.Equal(profile.Local, root.TryGetProperty("timings_per_token", out JsonElement timings) && timings.GetBoolean());
            Assert.Equal(profile.Local, root.TryGetProperty("return_progress", out JsonElement progress) && progress.GetBoolean());
            string limit = profile.MaxTokensField == MaxTokensField.MaxCompletionTokens ? "max_completion_tokens" : "max_tokens";
            Assert.Equal(Math.Min(request.MaxOutputTokens, profile.MaxOutputTokens), root.GetProperty(limit).GetInt32());
        }
    }

    [Fact]
    public void A_request_that_ends_with_an_answer_is_refused_before_anything_is_sent()
    {
        var prefill = new ModelRequest(System, [new UserMessage("Hi."), new AssistantMessage([new TextBlock("Sure, ")])], [], 100, ModelEffort.None);

        Ag1Exception refused = Assert.Throws<Ag1Exception>(() => OpenAiRequest.Build(prefill, Local));

        Assert.Equal(ErrorCodes.ProviderRequestInvalid, refused.Code);
    }

    [Fact]
    public void Reasoning_and_opaque_blocks_are_never_sent_back_and_an_answer_s_text_is_joined_as_it_streamed()
    {
        string body = Encoding.UTF8.GetString(OpenAiRequest.Body(Scenarios()["reasoning-not-sent"].Request, Local));

        Assert.DoesNotContain("Look first.", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Signed, from Anthropic.", body, StringComparison.Ordinal);
        Assert.DoesNotContain("EqQBCgIYAhIM", body, StringComparison.Ordinal);
        Assert.DoesNotContain("redacted_thinking", body, StringComparison.Ordinal);
        Assert.Contains("\"content\":\"Done. Really.\"", body, StringComparison.Ordinal);

        // An answer of reasoning alone is left out; one of calls alone has no text.
        JsonElement messages = Parse(Scenarios()["answers-without-text"]).GetProperty("messages");
        Assert.Equal(["system", "user", "user", "assistant", "tool", "user"], messages.EnumerateArray().Select(static message => message.GetProperty("role").GetString()!), StringComparer.Ordinal);
        Assert.Equal(JsonValueKind.Null, messages[3].GetProperty("content").ValueKind);
        Assert.False(messages[1].TryGetProperty("tool_calls", out _));
    }

    [Fact]
    public void A_call_s_arguments_are_its_text_when_that_is_one_object_and_the_empty_object_otherwise()
    {
        JsonElement calls = Parse(Scenarios()["call-input-not-object"]).GetProperty("messages")[2].GetProperty("tool_calls");

        Assert.Equal(
            ["{}", "{}", "{}", "{ \"path\" : \"a.txt\" ,\n \"n\": 1.50 }"],
            calls.EnumerateArray().Select(static call => call.GetProperty("function").GetProperty("arguments").GetString()!),
            StringComparer.Ordinal);
        Assert.All(calls.EnumerateArray(), static call => Assert.Equal("function", call.GetProperty("type").GetString()));
    }

    [Fact]
    public void One_request_s_head_and_history_are_a_byte_prefix_of_the_next_one_s()
    {
        ModelMessage[] first =
        [
            new UserMessage("Read a.txt."),
            new AssistantMessage([new ThinkingBlock("Plan."), new ToolCallBlock("call_1", "read", """{"path":"a.txt"}""")]),
            new ToolResultMessage("call_1", "one", IsError: false),
        ];
        ModelMessage[] second = [.. first, new AssistantMessage([new TextBlock("It says one.")]), new UserMessage("Thanks.")];
        foreach (ProviderProfile profile in (ProviderProfile[])[Local, Hosted])
        {
            string one = Encoding.UTF8.GetString(OpenAiRequest.Body(new ModelRequest(System, [.. first, new UserMessage("TAIL-1")], [Read, Ls], 4_096, ModelEffort.None), profile));
            string two = Encoding.UTF8.GetString(OpenAiRequest.Body(new ModelRequest(System, [.. second, new UserMessage("TAIL-2")], [Read, Ls], 4_096, ModelEffort.None), profile));

            string headAndHistory = one[..one.IndexOf(",{\"role\":\"user\",\"content\":\"TAIL-1\"", StringComparison.Ordinal)];
            Assert.StartsWith(headAndHistory, two, StringComparison.Ordinal);
            Assert.StartsWith("{\"model\":", headAndHistory, StringComparison.Ordinal);
            Assert.True(headAndHistory.IndexOf("\"tools\":", StringComparison.Ordinal) < headAndHistory.IndexOf("\"messages\":", StringComparison.Ordinal));
            Assert.DoesNotContain("TAIL-1", two, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_local_profile_sends_no_key_and_a_hosted_one_names_its_key_by_reference_with_the_bearer_prefix()
    {
        (ModelRequest request, _) = Scenarios()["tool-round"];
        EgressRequest local = OpenAiRequest.Build(request, Local);
        EgressRequest hosted = OpenAiRequest.Build(request, Hosted with { BaseUrl = new Uri("https://gateway.example.test/openai/") });

        Assert.Equal(("POST", "http://127.0.0.1:8080/v1/chat/completions"), (local.Method, local.Uri.AbsoluteUri));
        Assert.Equal([new("content-type", "application/json"), new("accept", "text/event-stream")], local.Headers);
        Assert.Empty(local.SecretHeaders);
        Assert.Equal(["http://127.0.0.1:8080"], local.Scope.Origins);
        Assert.True(local.Scope.Local);
        Assert.Equal(OpenAiRequest.Body(request, Local), local.Body!.Value.ToArray());

        Assert.Equal("https://gateway.example.test/openai/v1/chat/completions", hosted.Uri.AbsoluteUri);
        Assert.Equal([new SecretHeader("authorization", "hosted", "Bearer ")], hosted.SecretHeaders);
        Assert.False(hosted.Scope.Local);
        Assert.DoesNotContain(hosted.Headers, static header => string.Equals(header.Key, "authorization", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_local_default_profile_is_an_attached_loopback_server_without_a_key()
    {
        ProviderProfile profile = ProviderProfile.LocalDefault;

        Assert.Equal(("local", ProviderProtocol.OpenAiCompat, "http://127.0.0.1:8080/", "local", true, (string?)null), (profile.Id, profile.Protocol, profile.BaseUrl.AbsoluteUri, profile.Model, profile.Local, profile.SecretRef));
        Assert.Null(profile.Check());
        Assert.Equal((600_000, 60_000), (profile.EffectivePrefillTimeoutMs, profile.EffectiveIdleTimeoutMs));
        Assert.Equal("http://127.0.0.1:8080/health", OpenAiRequest.Endpoint(profile, "/health").AbsoluteUri);
    }

    private static JsonElement Parse((ModelRequest Request, ProviderProfile Profile) scenario)
    {
        using JsonDocument document = JsonDocument.Parse(OpenAiRequest.Body(scenario.Request, scenario.Profile));
        return document.RootElement.Clone();
    }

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
