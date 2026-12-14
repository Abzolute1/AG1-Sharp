using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Host.Egress;
using Ag1.Host.Providers;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Providers.Keys;

/// <summary>
/// A local model whose template takes <c>off</c> though its server never lists it (2026-12-04, D-P8-94): llama.cpp b12973 reports
/// Qwen 4's efforts as low, high and xhigh, having tried six fixed words, none of them <c>off</c>. The detector reads the template text
/// from the same read-only GET of <c>/props</c> and offers Off only when the template's own effort test lists the quoted word; Off goes
/// as <c>off</c>, every other level as itself, and a session with no choice is sent High. A template whose <c>off</c> belongs to
/// anything else offers no Off. The templates are short excerpts written for these tests, with the same test as Qwen 4's.
/// </summary>
public sealed class OffInTemplateTests : IAsyncDisposable
{
    /// <summary>Qwen 4's effort test, as its template has it (2026-12-04), in a few lines.</summary>
    public const string Qwen4Excerpt = """
        {%- set reasoning_effort = reasoning_effort | default(none) -%}
        {%- if reasoning_effort is not none and reasoning_effort not in ('xhigh', 'high', 'low', 'off') -%}
            {{- raise_exception('Unexpected reasoning effort ' ~ reasoning_effort ~ '.') -}}
        {%- endif -%}
        {%- set effort = reasoning_effort if reasoning_effort is not none else 'high' -%}
        {{- '<|im_start|>system\nReasoning effort is set to ' + effort + '.' -}}
        """;

    /// <summary>A template that says <c>off</c> only of other things: another variable's test, a message, a comparison.</summary>
    public const string UnrelatedOff = """
        {%- if reasoning_effort is not none and reasoning_effort not in ('xhigh', 'high', 'low') -%}
            {{- raise_exception('Supported efforts are xhigh, high and low; off is not one of them.') -}}
        {%- endif -%}
        {%- if cache_mode in ('on', 'off') -%}{%- endif -%}
        {%- if reasoning_effort == 'off' -%}{%- endif -%}
        """;

    private readonly FixtureServer _server = new();

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Theory]
    [InlineData(Qwen4Excerpt, true)]
    [InlineData("""{% if reasoning_effort in ["low", "off"] %}{% endif %}""", true)]
    [InlineData("""{% if reasoning_effort not in ('low', 'high') %}{% endif %}""", false)]
    [InlineData(UnrelatedOff, false)]
    [InlineData("""{% if my_reasoning_effort in ('low', 'off') %}{% endif %}""", false)]
    [InlineData("""{% if reasoning_effort in ('low', 'offline') %}{% endif %}""", false)]
    [InlineData("""{% if reasoning_effort not in ('low') %}{{ raise_exception('use off') }}{% endif %}""", false)]
    [InlineData("""{% if reasoning_effort in ('low') %}{% endif %}{% if reasoning_effort not in ('off') %}{% endif %}""", true)]
    [InlineData("""{% if reasoning_effort in ('OFF', 'Off') %}{% endif %}""", false)]
    [InlineData("""{% if reasoning_effort in ('a', 'b', 'c', 'd', 'e', 'f', 'g', 'h', 'i', 'j', 'k', 'l', 'off') %}{% endif %}""", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_the_templates_own_effort_test_listing_the_quoted_word_counts(string? template, bool lists)
    {
        Assert.Equal(lists, TemplateTest.Lists(template, "reasoning_effort", "off"));
    }

    /// <summary>
    /// The words a template's own tests of one variable list (2026-12-10, for a server that lists none): their union in the order first
    /// seen, lower-case words of at most 16 letters, distinct, at most 12; nothing from another variable's test, a message or a comparison.
    /// </summary>
    [Theory]
    [InlineData(Qwen4Excerpt, "xhigh,high,low,off")]
    [InlineData(UnrelatedOff, "xhigh,high,low")]
    [InlineData("""{% if reasoning_effort in ('low', 'high') %}{% endif %}{% if reasoning_effort not in ["high", "max"] %}{% endif %}""", "low,high,max")]
    [InlineData("""{% if cache_mode in ('on', 'off') %}{% endif %}{% if my_reasoning_effort in ('low') %}{% endif %}{% if reasoning_effort == 'off' %}{% endif %}""", "")]
    [InlineData("""{% if reasoning_effort in ('High', '', 'x2', 'low-ish', 'abcdefghijklmnopq', 'abcdefghijklmnop', 'low', 'low') %}{% endif %}""", "abcdefghijklmnop,low")]
    [InlineData("""{% if reasoning_effort in ('a', 'b', 'c', 'd', 'e', 'f', 'g', 'h', 'i', 'j', 'k', 'l', 'off') %}{% endif %}""", "a,b,c,d,e,f,g,h,i,j,k,l")]
    [InlineData("""{{ raise_exception('use one of low, high') }}""", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void The_words_are_the_union_of_the_variables_own_tests_within_the_bounds_of_a_level(string? template, string words)
    {
        Assert.Equal(words.Length == 0 ? [] : words.Split(','), TemplateTest.Words(template, "reasoning_effort"), StringComparer.Ordinal);
    }

    [Fact]
    public void A_template_longer_than_the_bound_lists_nothing()
    {
        string template = "{% if reasoning_effort in ('low', 'off') %}{% endif %}";
        string longer = template + new string(' ', TemplateTest.MaxLength - template.Length + 1);

        Assert.Equal(["low", "off"], TemplateTest.Words(template + new string(' ', TemplateTest.MaxLength - template.Length), "reasoning_effort"), StringComparer.Ordinal);
        Assert.Empty(TemplateTest.Words(longer, "reasoning_effort"));
        Assert.False(TemplateTest.Lists(longer, "reasoning_effort", "off"));
    }

    [Fact]
    public async Task Off_is_offered_first_and_sent_as_off_and_a_session_with_no_choice_is_sent_high()
    {
        _server.Respond(seen => Llama(seen, Qwen4Excerpt));
        await using HostBench bench = await HostBench.StartAsync(providers: Composition());
        TestClient owner = await bench.ConnectAsync();
        string id = Id();

        ModelListBody models = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody());
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);
        await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody(id, session.SessionId));
        await owner.PromptAsync(session.SessionId, "Default.");
        foreach (string level in new[] { "none", "low", "xhigh" })
        {
            await owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody(id, session.SessionId, level));
            await owner.PromptAsync(session.SessionId, "At " + level + ".");
        }

        await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody(id, session.SessionId, "medium")));
        ModelInfoBody served = Assert.Single(models.Models!, model => string.Equals(model.Id, id, StringComparison.Ordinal));
        Assert.True(served.Reasoning.Controllable);
        Assert.Equal(["none", "low", "high", "xhigh"], served.Reasoning.Levels.Select(static level => level.Value), StringComparer.Ordinal);
        Assert.Equal(["Off", "Low", "High", "Extra high"], served.Reasoning.Levels.Select(static level => level.Label), StringComparer.Ordinal);
        List<JsonElement> sent = Sent();
        Assert.Equal(["high", "off", "low", "xhigh"], sent.Select(static body => body.GetProperty("reasoning_effort").GetString()), StringComparer.Ordinal);

        // The server names a file that is no library model's: its family is unknown, and no request carries sampling.
        Assert.All(sent, static body => Assert.False(body.TryGetProperty("temperature", out _) || body.TryGetProperty("top_p", out _) || body.TryGetProperty("top_k", out _)));

        // The detector only reads: GETs of the list and /props, and no chat request beyond the four turns' own.
        Assert.Equal(4, sent.Count);
        Assert.All(_server.Requests.Where(static seen => seen.Target is "/v1/models" or "/props"), static seen => Assert.Equal("GET", seen.Method));
    }

    [Fact]
    public async Task A_template_whose_off_belongs_to_something_else_offers_no_off()
    {
        _server.Respond(seen => Llama(seen, UnrelatedOff));
        await using HostBench bench = await HostBench.StartAsync(providers: Composition());
        TestClient owner = await bench.ConnectAsync();
        string id = Id();

        ModelListBody models = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody());
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript: null);

        ModelInfoBody served = Assert.Single(models.Models!, model => string.Equals(model.Id, id, StringComparison.Ordinal));
        Assert.Equal(["low", "high", "xhigh"], served.Reasoning.Levels.Select(static level => level.Value), StringComparer.Ordinal);
        await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody(id, session.SessionId, "none")));
    }

    private ProviderComposition Composition() =>
        new(null, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [_server.Origin], Detect: [new("llamacpp", _server.Origin)]);

    private string Id() => "local-llamacpp-" + _server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private List<JsonElement> Sent() => [.. _server.Requests
        .Where(static seen => seen.Target.StartsWith("/v1/chat/completions", StringComparison.Ordinal))
        .Select(static seen => JsonDocument.Parse(seen.Body).RootElement.Clone())];

    /// <summary>The fixture's llama.cpp serving a Qwen 4 file: its levels as b12973 reports them, its template and a file no library has.</summary>
    private static FixtureAnswer Llama(FixtureRequest seen, string template) => seen.Target switch
    {
        "/v1/models" => FixtureAnswer.Text(200, """{"object":"list","data":[{"id":"Qwen4-35B-A3B-UD-Q4_K_XL-00001-of-00002","object":"model"}]}"""),
        "/props" => FixtureAnswer.Text(200, "{\"default_generation_settings\":{\"n_ctx\":131072},\"model_path\":\"C:\\\\nowhere\\\\Qwen4-35B-A3B-UD-Q4_K_XL-00001-of-00002.gguf\",\"chat_template\":"
            + "\"" + JsonEncodedText.Encode(template) + "\"" + ",\"chat_template_caps\":{\"supports_reasoning_effort\":true,\"reasoning_effort_levels\":[\"low\",\"high\",\"xhigh\"],\"reasoning_effort_rejected\":[\"minimal\",\"medium\",\"max\"]}}"),
        "/v1/chat/completions" => FixtureAnswer.EventStream(
            "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Done.\"},\"finish_reason\":null}]}\n\n",
            "data: {\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":1}}\n\n",
            "data: [DONE]\n\n"),
        _ => FixtureAnswer.Text(404, "not found"),
    };
}
