using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.Egress;
using Ag1.Host.LocalModels.Settings;
using Ag1.Host.Providers;
using Ag1.Host.Providers.Catalog;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;
using Ag1.Kernel;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Providers.Keys;

/// <summary>
/// Strata, a program that answers llama.cpp's paths at llama.cpp's port without being it (engine 0.1.77, read 2026-12-10): it says who it
/// is in <c>build_info</c>, lists no efforts in <c>chat_template_caps</c> though its template's own effort test lists xhigh, high, low
/// and off, and names its own prepared file as the model, saying the family at <c>/health</c>. The Host shows it under its own name with
/// llama.cpp's provider id, offers the template's levels (Off sent as <c>off</c>, with Qwen 4's non-thinking sampling), and gives its
/// Qwen 4 the long answers the library's Qwen 4 has. A llama.cpp is read and sent exactly as before, and never asked <c>/health</c>.
/// The answers are written for these tests after the measured ones, the template a short excerpt with the same effort test: nothing is
/// contacted.
/// </summary>
public sealed class StrataTests : IAsyncDisposable
{
    /// <summary>Strata's Qwen 4 template, as far as its effort test goes: the test, a message that names the words, and comparisons.</summary>
    public const string StrataExcerpt = """
        {%- set reasoning_effort = reasoning_effort | default(none) -%}
        {%- if reasoning_effort is not none and reasoning_effort not in ('xhigh', 'high', 'low', 'off') -%}
            {{- raise_exception('Unexpected reasoning effort ' ~ reasoning_effort ~ '. Supported efforts are xhigh, high, low and off.') -}}
        {%- endif -%}
        {%- if reasoning_effort == 'off' -%}{{- '<think>\n\n</think>\n\n' -}}{%- endif -%}
        {%- set effort = reasoning_effort if reasoning_effort is not none else 'high' -%}
        """;

    /// <summary>A template with no effort test at all.</summary>
    public const string NoEffortTest = """{%- for message in messages -%}{{- message.content -}}{%- endfor -%}""";

    /// <summary>Strata's health, as measured.</summary>
    public const string StrataHealth = """{"status":"ok","max_context":131072,"model":"qwen4-35b-a3b-ud-q4_k_xl","family":"qwen4","images":true,"api_key":false,"image_generation":false,"loaded":true,"service":"strata"}""";

    private const string Strata = "Strata 0.1.77";
    private const string Llama = "b12973-59b716523";

    private readonly FixtureServer _server = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public void The_shipped_catalog_names_strata_alike_to_llamacpp_only()
    {
        CatalogLocalServer llama = Kind("llamacpp");

        CatalogAlike strata = Assert.Single(llama.Alike!);
        Assert.Equal(("Strata", "/props", "build_info", "Strata "), (strata.DisplayName, strata.Is.Path, strata.Is.Field, strata.Is.Prefix));
        Assert.Equal(new CatalogTemplateLevels("/props", "chat_template", "reasoning_effort"), strata.LevelsInTemplate);
        Assert.Equal(new CatalogLookup("/health", "family"), strata.Family);
        Assert.All(ShippedCatalog.Shipped.Local.Servers.Where(static server => !string.Equals(server.Kind, "llamacpp", StringComparison.Ordinal)), static server => Assert.Null(server.Alike));
    }

    [Fact]
    public async Task Strata_is_shown_under_its_own_name_with_the_templates_levels_and_off_carries_qwen4_s_sampling()
    {
        _server.Respond(seen => Answer(seen.Target, Props(Strata, StrataExcerpt, levels: null), (200, StrataHealth)));
        await using HostBench bench = await HostBench.StartAsync(providers: Composition());
        TestClient owner = await bench.ConnectAsync();
        string id = "local-llamacpp-" + _server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);

        ProviderListBody providers = await owner.CallAsync<EmptyBody, ProviderListBody>(UiMethods.ProviderList, new EmptyBody());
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

        ProviderBody local = Assert.Single(providers.Providers, static provider => string.Equals(provider.Kind, ProviderWords.Local, StringComparison.Ordinal));
        Assert.Equal((id, "Strata on this PC"), (local.Id, local.DisplayName));
        ModelInfoBody served = Assert.Single(models.Models!, model => string.Equals(model.Id, id, StringComparison.Ordinal));
        Assert.True(served.Reasoning.Controllable);
        Assert.Equal(["none", "low", "high", "xhigh"], served.Reasoning.Levels.Select(static level => level.Value), StringComparer.Ordinal);

        // With the Host's own wiring, the family Strata says gives its Qwen 4 the long answers: min(65,536, window / 2), as a client sees it.
        ModelProfileBody profile = Assert.Single(models.Profiles, model => string.Equals(model.Id, id, StringComparison.Ordinal));
        Assert.Equal((131_072, 65_536), (profile.ContextWindow, profile.MaxOutputTokens));
        List<JsonElement> sent = [.. _server.Requests
            .Where(static seen => seen.Target.StartsWith("/v1/chat/completions", StringComparison.Ordinal))
            .Select(static seen => JsonDocument.Parse(seen.Body).RootElement.Clone())];
        Assert.Equal(["high", "off", "low", "xhigh"], sent.Select(static body => body.GetProperty("reasoning_effort").GetString()), StringComparer.Ordinal);

        // Off carries Qwen 4's non-thinking values, the family being the one Strata says; every other level carries none.
        JsonElement off = sent[1];
        Assert.Equal((0.7, 0.8, 20), (off.GetProperty("temperature").GetDouble(), off.GetProperty("top_p").GetDouble(), off.GetProperty("top_k").GetInt32()));
        Assert.All((JsonElement[])[sent[0], sent[2], sent[3]], static body => Assert.False(body.TryGetProperty("temperature", out _) || body.TryGetProperty("top_p", out _) || body.TryGetProperty("top_k", out _)));
        Assert.All(_server.Requests.Where(static seen => seen.Target is "/v1/models" or "/props" or "/health"), static seen => Assert.Equal("GET", seen.Method));
    }

    [Theory]
    [InlineData(131_072, 65_536)]
    [InlineData(100_000, 50_000)]
    public async Task Strata_s_qwen4_answers_up_to_65536_tokens_or_half_its_window(int window, int limit)
    {
        (ProviderView view, IReadOnlyList<string> asked) = await ViewAsync(Props(Strata, StrataExcerpt, levels: null, window), (200, StrataHealth));

        Assert.Equal("Strata on this PC", view.DisplayName);
        Assert.Equal(["/v1/models", "/props", "/health"], asked, StringComparer.Ordinal);
        ProviderProfile profile = Assert.Single(view.Models).Profile!;
        Assert.Equal((view.Id, limit, (int?)65_536), (profile.Id, profile.MaxOutputTokens, profile.OutputCeiling));
        Assert.Equal(limit, KernelOptions.OutputLimitOf(profile));
        Assert.Equal(["none", "low", "high", "xhigh"], profile.Reasoning!.Levels);
        Assert.Equal(("off", PublisherSampling.Qwen4NonThinking), (profile.Reasoning.OffWord, profile.Reasoning.OffSampling));
    }

    [Fact]
    public async Task The_same_answers_from_llamacpp_are_read_and_shown_as_before_and_health_is_never_asked()
    {
        (FoundServer found, IReadOnlyList<string> asked) = await FindAsync(Props(Llama, StrataExcerpt, levels: null), (200, StrataHealth));
        (ProviderView view, _) = await ViewAsync(Props(Llama, StrataExcerpt, levels: null), (200, StrataHealth));

        Assert.Equal(["/v1/models", "/props"], asked, StringComparer.Ordinal);
        Assert.Null(found.DisplayName);
        FoundModel model = Assert.Single(found.Models);
        Assert.Null(model.Levels);
        Assert.Null(model.Family);
        Assert.Equal("llama.cpp on this PC", view.DisplayName);
        DirectoryModel served = Assert.Single(view.Models);
        Assert.Empty(served.Facts.Levels);
        Assert.Null(served.Profile!.Reasoning!.EffortPath);
        Assert.Null(served.Profile.Reasoning.OffSampling);
        Assert.Null(served.Profile.OutputCeiling);
        Assert.True(KernelOptions.OutputLimitOf(served.Profile) <= KernelOptions.UsualOutputCeiling);
    }

    [Fact]
    public async Task A_llamacpp_that_lists_its_own_levels_keeps_them_whatever_its_template_lists()
    {
        const string Other = """{% if reasoning_effort not in ('minimal', 'medium', 'max') %}{% endif %}""";
        (FoundServer found, IReadOnlyList<string> asked) = await FindAsync(Props(Llama, Other, levels: """["low","high","xhigh"]"""), (200, StrataHealth));

        Assert.Equal(["/v1/models", "/props"], asked, StringComparer.Ordinal);
        Assert.Null(found.DisplayName);
        Assert.Equal(["low", "high", "xhigh"], Assert.Single(found.Models).Levels!, StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_strata_whose_template_has_no_effort_test_is_found_without_levels_and_still_named_strata()
    {
        (ProviderView view, _) = await ViewAsync(Props(Strata, NoEffortTest, levels: null), (200, StrataHealth));

        Assert.Equal("Strata on this PC", view.DisplayName);
        DirectoryModel served = Assert.Single(view.Models);
        Assert.Empty(served.Facts.Levels);
        Assert.False(served.Facts.Controllable);
        Assert.Null(served.Profile!.Reasoning!.EffortPath);
    }

    [Theory]
    [InlineData(404, "not found", null)]
    [InlineData(200, "ok", null)]
    [InlineData(200, """{"status":"ok"}""", null)]
    [InlineData(200, """{"status":"ok","family":"gemma3"}""", "gemma3")]
    [InlineData(200, """{"status":"ok","family":"Qwen4"}""", null)]
    [InlineData(200, """{"status":"ok","family":"qwen4-moe"}""", null)]
    [InlineData(200, """{"status":"ok","family":"qwen4abcdefghijkl"}""", null)]
    [InlineData(200, """{"status":"ok","family":""}""", null)]
    [InlineData(200, """{"status":"ok","family":4}""", null)]
    public async Task A_strata_that_says_no_clean_qwen4_family_keeps_the_templates_levels_without_sampling_or_long_answers(int status, string health, string? family)
    {
        (FoundServer found, IReadOnlyList<string> asked) = await FindAsync(Props(Strata, StrataExcerpt, levels: null), (status, health));
        (ProviderView view, _) = await ViewAsync(Props(Strata, StrataExcerpt, levels: null), (status, health));

        Assert.Equal(["/v1/models", "/props", "/health"], asked, StringComparer.Ordinal);
        Assert.Equal(("Strata", family), (found.DisplayName, Assert.Single(found.Models).Family));
        ProviderProfile profile = Assert.Single(view.Models).Profile!;
        Assert.Equal(["none", "low", "high", "xhigh"], profile.Reasoning!.Levels);
        Assert.Equal("off", profile.Reasoning.OffWord);
        Assert.Null(profile.Reasoning.OffSampling);
        Assert.Null(profile.OutputCeiling);
        Assert.Equal(8_192, profile.MaxOutputTokens);
    }

    [Fact]
    public async Task A_strata_that_lists_its_own_levels_uses_them_and_its_template_only_for_off()
    {
        (FoundServer found, _) = await FindAsync(Props(Strata, StrataExcerpt, levels: """["low","high"]"""), (200, StrataHealth));

        // The template's xhigh is not taken: only the existing test for off reads it.
        Assert.Equal(["off", "low", "high"], Assert.Single(found.Models).Levels!, StringComparer.Ordinal);
        Assert.Equal("Strata", found.DisplayName);
    }

    [Fact]
    public async Task A_file_the_library_knows_keeps_its_own_facts_over_the_family_strata_says()
    {
        var own = new WireSampling(0.6, 0.9, 40);

        (ProviderView view, _) = await ViewAsync(Props(Strata, StrataExcerpt, levels: null), (200, StrataHealth), samplingOf: _ => own, longAnswersOf: static _ => true);

        Assert.Equal(own, Assert.Single(view.Models).Profile!.Reasoning!.OffSampling);
    }

    [Fact]
    public void Only_a_qwen4_family_word_has_the_cards_values_and_long_answers()
    {
        Assert.Equal(PublisherSampling.Qwen4NonThinking, PublisherSampling.OffOfFamily("qwen4"));
        Assert.Equal(PublisherSampling.Qwen4NonThinking, PublisherSampling.OffOfFamily("qwen4moe"));
        Assert.True(PublisherSampling.IsQwen4Family("qwen4"));
        Assert.All(["qwen3", "qwen", "gemma3", "xqwen4", "Qwen4"], static word =>
        {
            Assert.Null(PublisherSampling.OffOfFamily(word));
            Assert.False(PublisherSampling.IsQwen4Family(word));
        });
    }

    [Fact]
    public void A_catalogs_alike_program_that_breaks_a_rule_is_refused_with_its_kind_named()
    {
        CatalogLocalServer llama = Kind("llamacpp");
        CatalogAlike strata = llama.Alike![0];
        (string Rule, CatalogAlike Alike)[] broken =
        [
            ("its display name is 1 to 32 printable characters", strata with { DisplayName = string.Empty }),
            ("its display name is 1 to 32 printable characters", strata with { DisplayName = new string('S', 33) }),
            ("its display name is 1 to 32 printable characters", strata with { DisplayName = "Strata\n" }),
            ("its test reads a member of a path and names a prefix of 1 to 32 printable ASCII characters", strata with { Is = strata.Is with { Path = "props" } }),
            ("its test reads a member of a path and names a prefix of 1 to 32 printable ASCII characters", strata with { Is = strata.Is with { Field = "build info" } }),
            ("its test reads a member of a path and names a prefix of 1 to 32 printable ASCII characters", strata with { Is = strata.Is with { Prefix = string.Empty } }),
            ("its test reads a member of a path and names a prefix of 1 to 32 printable ASCII characters", strata with { Is = strata.Is with { Prefix = new string('S', 33) } }),
            ("its test reads a member of a path and names a prefix of 1 to 32 printable ASCII characters", strata with { Is = strata.Is with { Prefix = "Stratä " } }),
            ("its template's levels are read from a member of a path and name one variable", strata with { LevelsInTemplate = strata.LevelsInTemplate! with { Path = "props" } }),
            ("its template's levels are read from a member of a path and name one variable", strata with { LevelsInTemplate = strata.LevelsInTemplate! with { Field = "chat-template" } }),
            ("its template's levels are read from a member of a path and name one variable", strata with { LevelsInTemplate = strata.LevelsInTemplate! with { Member = "settings.reasoning_effort" } }),
            ("its family is a member of a path", strata with { Family = new CatalogLookup("//health", "family") }),
            ("its family is a member of a path", strata with { Family = new CatalogLookup("/health", "") }),
        ];

        foreach ((string rule, CatalogAlike alike) in broken)
        {
            CatalogLocalFile local = ShippedCatalog.Shipped.Local with
            {
                Servers = [.. ShippedCatalog.Shipped.Local.Servers.Select(server => ReferenceEquals(server, llama) ? server with { Alike = [alike] } : server)],
            };
            InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => new ShippedCatalog(ShippedCatalog.Shipped.Files, local));
            Assert.Contains(rule, refused.Message, StringComparison.Ordinal);
            Assert.Contains("local-servers, llamacpp, alike", refused.Message, StringComparison.Ordinal);
        }

        // Without the member, and with it as shipped, the catalog is valid.
        _ = new ShippedCatalog(ShippedCatalog.Shipped.Files, ShippedCatalog.Shipped.Local with { Servers = [.. ShippedCatalog.Shipped.Local.Servers.Select(static server => server with { Alike = null })] });
        _ = new ShippedCatalog(ShippedCatalog.Shipped.Files, ShippedCatalog.Shipped.Local);
    }

    private static CatalogLocalServer Kind(string kind) =>
        ShippedCatalog.Shipped.Local.Servers.Single(server => string.Equals(server.Kind, kind, StringComparison.Ordinal));

    private ProviderComposition Composition() =>
        new(null, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [_server.Origin], Detect: [new("llamacpp", _server.Origin)]);

    /// <summary>
    /// <c>/props</c> as Strata or llama.cpp gives it: its build, its template, its caps with <paramref name="levels"/> when given, and a
    /// prepared file no library has.
    /// </summary>
    private static string Props(string build, string template, string? levels, int window = 131_072) =>
        "{\"default_generation_settings\":{\"n_ctx\":" + window.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"params\":{}},\"total_slots\":1"
        + ",\"model_alias\":\"qwen4-35b-a3b-ud-q4_k_xl\",\"chat_template\":\"" + JsonEncodedText.Encode(template) + "\""
        + ",\"chat_template_caps\":{\"supports_tools\":true,\"supports_tool_calls\":true,\"supports_system_role\":true,\"supports_parallel_tool_calls\":true,\"supports_preserve_reasoning\":true"
        + (levels is null ? string.Empty : ",\"reasoning_effort_levels\":" + levels) + "}"
        + ",\"model_path\":\"C:\\\\Strata-data\\\\models\\\\qwen4-35b-a3b\\\\prepared\\\\UD-Q4_K_XL\\\\trunk40.gguf\",\"build_info\":\"" + build + "\",\"modalities\":{\"vision\":true}}";

    /// <summary>The fixture's answer at <paramref name="target"/>: the list, <paramref name="props"/>, <paramref name="health"/>, a chat, else 404.</summary>
    private static FixtureAnswer Answer(string target, string props, (int Status, string Body) health) => target switch
    {
        "/v1/models" => FixtureAnswer.Text(200, """{"object":"list","data":[{"id":"qwen4-35b-a3b-ud-q4_k_xl","object":"model","owned_by":"strata"}]}"""),
        "/props" => FixtureAnswer.Text(200, props),
        "/health" => FixtureAnswer.Text(health.Status, health.Body),
        "/v1/chat/completions" => FixtureAnswer.EventStream(
            "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Done.\"},\"finish_reason\":null}]}\n\n",
            "data: {\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":1}}\n\n",
            "data: [DONE]\n\n"),
        _ => FixtureAnswer.Text(404, "not found"),
    };

    /// <summary>An egress that answers the detector's GETs as <see cref="Answer"/> does, in memory.</summary>
    private static ScriptedEgress Egress(string props, (int Status, string Body) health) =>
        new((request, _) =>
        {
            (int status, string body) = request.Uri.AbsolutePath switch
            {
                "/v1/models" => (200, """{"object":"list","data":[{"id":"qwen4-35b-a3b-ud-q4_k_xl","object":"model","owned_by":"strata"}]}"""),
                "/props" => (200, props),
                "/health" => health,
                _ => (404, "not found"),
            };
            return Task.FromResult(ScriptedEgress.Response(new MemoryStream(Encoding.UTF8.GetBytes(body)), status, contentType: "application/json"));
        });

    /// <summary>What the detector finds of one llama.cpp candidate answering so, and the paths it asked, in order.</summary>
    private static async Task<(FoundServer Found, IReadOnlyList<string> Asked)> FindAsync(string props, (int Status, string Body) health)
    {
        ScriptedEgress egress = Egress(props, health);
        var detector = new LocalDetector(egress, TimeProvider.System, [new LocalCandidate(Kind("llamacpp"), "http://127.0.0.1:8080", 8080)]);

        FoundServer found = Assert.Single(await detector.FindAsync(Ct));

        Assert.All(egress.Sent, static sent => Assert.Equal("GET", sent.Method));
        return (found, [.. egress.Sent.Select(static sent => sent.Uri.AbsolutePath)]);
    }

    /// <summary>
    /// The provider view of one llama.cpp candidate answering so, the file's facts as <paramref name="samplingOf"/> and
    /// <paramref name="longAnswersOf"/> say (by default, a file no library has); the family's are the directory's own.
    /// </summary>
    private static async Task<(ProviderView View, IReadOnlyList<string> Asked)> ViewAsync(string props, (int Status, string Body) health, Func<string, WireSampling?>? samplingOf = null, Func<string, bool>? longAnswersOf = null)
    {
        ScriptedEgress egress = Egress(props, health);
        var detector = new LocalDetector(egress, TimeProvider.System, [new LocalCandidate(Kind("llamacpp"), "http://127.0.0.1:9932", 9932)]);
        await using var directory = new ProviderDirectory(ShippedCatalog.Shipped, new ProviderStateStore(Path.Combine(Path.GetTempPath(), "ag1s-strata-never-written")), new NoSecrets(), egress, TimeProvider.System, detector, [], readLists: false)
        {
            OffSamplingOf = samplingOf ?? (static _ => null),
            LongAnswersOf = longAnswersOf ?? (static _ => false),
        };
        await directory.RefreshAsync([], force: true, Ct);

        Assert.All(egress.Sent, static sent => Assert.Equal("GET", sent.Method));
        ProviderView view = Assert.Single(directory.Snapshot().Providers, static view => string.Equals(view.Kind, ProviderWords.Local, StringComparison.Ordinal));
        Assert.Equal("local-llamacpp-9932", view.Id);
        return (view, [.. egress.Sent.Select(static sent => sent.Uri.AbsolutePath)]);
    }

    /// <summary>A vault that holds nothing.</summary>
    private sealed class NoSecrets : Ag1.Domain.Ports.ISecretStore
    {
        public ValueTask<SecretStatus> SetAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken) => throw new InvalidOperationException("nothing is stored");

        public ValueTask<string> FingerprintAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken) => ValueTask.FromResult("00000000");

        public ValueTask<SecretStatus> StatusAsync(string kind, string name, CancellationToken cancellationToken) => ValueTask.FromResult(SecretStatus.Absent);

        public ValueTask<bool> DeleteAsync(string kind, string name, CancellationToken cancellationToken) => ValueTask.FromResult(false);
    }
}
