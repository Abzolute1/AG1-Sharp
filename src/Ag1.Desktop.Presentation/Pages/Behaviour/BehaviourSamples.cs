using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The scripted answers of Models → Defaults, Working memory and Agents: Opus 5.5, Sonnet 5.5 and Haiku 5.5 with an Anthropic key, Qwen
/// 3.6 on this PC, GPT-5.5 whose provider has no key; Sonnet 5.5 the model new sessions start with at High; Opus and Sonnet offer Ultra;
/// Opus works Roomy, Qwen at a fixed 48,000 tokens, the others Auto, each with the Host's one line on why; four agents at the same time;
/// new sessions of Opus start at Extra high, Ultra off. Changes are kept, so the gallery shows what a choice does.
/// </summary>
public static class BehaviourSamples
{
    private static readonly ModelReasoningBody Efforts = new(
        ProviderWords.Effort,
        [new("low", "Low"), new("medium", "Medium"), new("high", "High"), new("xhigh", "Extra high"), new("max", "Max")],
        Controllable: true,
        Default: "high");

    /// <summary>The profiles.</summary>
    public static IReadOnlyList<ModelProfileBody> Profiles { get; } =
    [
        Cloud("claude-opus-5-5"),
        Cloud("claude-sonnet-5-5"),
        Cloud("claude-haiku-5-5"),
        new("local", ModelProtocols.OpenAiCompat, "qwen3.6-35b-a3b", 90_000, 8_192, Local: true, "http://127.0.0.1:8080", NeedsKey: false, 120_000, 60_000, Served: "Qwen 3.6 35B-A3B", BuiltIn: true),
    ];

    /// <summary>What the Host states of each model.</summary>
    public static IReadOnlyList<ModelInfoBody> Models { get; } =
    [
        new("claude-opus-5-5", "claude-opus-5-5", "Opus 5.5", "anthropic", Efforts, ProviderWords.Ready, Shown: true, Available: true, Tested: true, 1_000_000, Ultra: true),
        new("claude-sonnet-5-5", "claude-sonnet-5-5", "Sonnet 5.5", "anthropic", Efforts, ProviderWords.Ready, Shown: true, Available: true, Tested: true, 1_000_000, Ultra: true),
        new("claude-haiku-5-5", "claude-haiku-5-5", "Haiku 5.5", "anthropic", Efforts with { Levels = [new("low", "Low"), new("medium", "Medium"), new("high", "High")] }, ProviderWords.Ready, Shown: true, Available: true, Tested: false, 200_000),
        new("local", "qwen3.6-35b-a3b", "Qwen 3.6 35B-A3B", "local-llama-8080", new ModelReasoningBody(ProviderWords.NoReasoning, [], Controllable: false), ProviderWords.Ready, Shown: true, Available: true, Tested: true, 90_000),
        new("openai-gpt-5-5", "gpt-5.5", "GPT-5.5", "openai", Efforts, ProviderWords.Ready, Shown: true, Available: false, Tested: false, 400_000, Ultra: true),
    ];

    /// <summary>The list of new sessions with <paramref name="chosen"/> their model.</summary>
    public static ModelListBody List(string? chosen) => new(Profiles, chosen, chosen, Effort: chosen is null ? null : "high", Models: Models);

    /// <summary>Gives <paramref name="calls"/> every answer of the three topics, keeping each change.</summary>
    public static void Install(SampleSettingsCalls calls)
    {
        ArgumentNullException.ThrowIfNull(calls);
        string? chosen = "claude-sonnet-5-5";
        int agents = AgentMethods.DefaultAgents;
        bool ultra = false;
        bool instructions = true;
        var levels = new Dictionary<string, string>(StringComparer.Ordinal) { ["claude-opus-5-5"] = "xhigh" };
        var modes = new Dictionary<string, ContextModeBody>(StringComparer.Ordinal)
        {
            ["claude-opus-5-5"] = new(MemoryWords.Roomy, "model", Profile: "claude-opus-5-5", Reason: "Kept at 180K: this session reads its files back often."),
            ["local"] = new(MemoryWords.Fixed, "model", 48_000, "local"),
        };
        string? cards = null;
        SessionSettingsBody Settings() => new(agents, agents, DefaultUltra: ultra ? true : null, Levels: levels.Count == 0 ? null : new Dictionary<string, string>(levels, StringComparer.Ordinal), Instructions: instructions ? null : false, ApprovalCards: cards);
        _ = calls
            .On<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, _ => List(chosen))
            .On<ModelSetBody, ModelListBody>(UiMethods.ModelSet, body =>
            {
                chosen = Profiles.Any(profile => string.Equals(profile.Id, body.Profile, StringComparison.Ordinal))
                    ? body.Profile
                    : throw new HostCallException("AG1-TEST-002", "There is no model profile '" + body.Profile + "'");
                return List(chosen);
            })
            .On<ContextModeReadBody, ContextModeBody>(ContextMethods.ModeRead, body => body.Profile is { } profile && modes.TryGetValue(profile, out ContextModeBody? mode) ? mode : new ContextModeBody(MemoryWords.Auto, "default", Profile: body.Profile, Reason: Starts(body.Profile)))
            .On<ContextModeSetBody, ContextModeBody>(ContextMethods.ModeSet, body =>
            {
                string profile = body.Profile ?? throw new HostCallException("AG1-TEST-003", "A working-memory setting is for a model or for a session: name one of them");
                ContextModeBody now = new(body.Mode ?? MemoryWords.Auto, "model", string.Equals(body.Mode, MemoryWords.Fixed, StringComparison.Ordinal) ? body.Ceiling : null, profile);
                modes[profile] = now;
                return now;
            })
            .On<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, _ => Settings())
            .On<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, body =>
            {
                agents = body.Agents switch
                {
                    null => agents,
                    >= AgentMethods.MinAgents and <= AgentMethods.MaxAgents and int limit => limit,
                    _ => throw new HostCallException("AG1-TEST-004", "Give the agents limit of new sessions, 1 to 16"),
                };
                ultra = body.Ultra ?? ultra;
                instructions = body.Instructions ?? instructions;
                cards = body.ApprovalCards is { } chosenCards ? (string.Equals(chosenCards, ApprovalCards.Full, StringComparison.Ordinal) ? chosenCards : null) : cards;
                foreach ((string profile, string? level) in body.Levels ?? new Dictionary<string, string?>(StringComparer.Ordinal))
                {
                    if (level is null)
                    {
                        _ = levels.Remove(profile);
                    }
                    else
                    {
                        levels[profile] = level;
                    }
                }

                return Settings();
            });
    }

    /// <summary>Where Auto starts for a model with no session yet, as the Host says it.</summary>
    private static string? Starts(string? profile) => profile switch
    {
        "local" => "Starts at 48K for a model on this PC and adjusts as each session shows what it needs.",
        null => null,
        _ => "Starts at 120K for this model and adjusts as each session shows what it needs.",
    };

    private static ModelProfileBody Cloud(string id) => new(id, ModelProtocols.Anthropic, id, 1_000_000, 64_000, Local: false, "https://api.anthropic.com:443", NeedsKey: true, 120_000, 60_000, BuiltIn: true);
}
