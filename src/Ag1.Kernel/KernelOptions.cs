using Ag1.Contracts.Model;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel;

/// <summary>The kernel's settings (design spec P3.4 contract 6, §7.12.2).</summary>
/// <param name="BoundaryKey">The random key the envelope boundary of every session is derived from; it never leaves the Host.</param>
public sealed record KernelOptions(ReadOnlyMemory<byte> BoundaryKey)
{
    /// <summary>
    /// The most model requests one turn may make, whatever the session does; null, as the Host leaves it, for no such cap (row D-P8-122,
    /// the owner's "I need to use goal or else it has a cap on turns?" of 2026-12-05). With null a turn of a plain chat runs until the
    /// model answers without a call, the owner stops it or an error ends it, as in other agent tools, and a turn of a goal at work is cut
    /// at <see cref="GoalRequestsPerTurn"/>. A subagent's turn is given its parent's <c>turns</c> here; a test sets a small cap.
    /// </summary>
    public int? MaxRequestsPerTurn { get; init; }

    /// <summary>
    /// The model requests after which a turn of a goal at work (executing or verifying) is cut when <see cref="MaxRequestsPerTurn"/> is
    /// null: the next turn, which the harness starts by itself under <see cref="ContinueGoals"/>, puts the goal's state before the model
    /// again (row D-P8-122).
    /// </summary>
    public const int GoalRequestsPerTurn = 50;

    /// <summary>
    /// Whether a turn that ends while the session's goal is still at work is followed at once by the next, in the harness's words,
    /// until the goal ends or something stops it (plan revision 171, row D-P8-93): so <see cref="GoalRequestsPerTurn"/> cuts a goal's
    /// work into turns and never ends it. The Host sets it for every session; off, as for a Kernel nobody configured, a goal's next
    /// turn is the owner's.
    /// </summary>
    public bool ContinueGoals { get; init; }

    /// <summary>
    /// Whether a plain turn of the owner's that ends with a question to the owner is followed by one small request for replies to offer as
    /// buttons (the decision card of 2026-12-10, <see cref="Turns.DecisionOffer"/>). The Host sets it for every session; off, as for a
    /// Kernel nobody configured and the replay fixtures, a turn makes only the requests of its work.
    /// </summary>
    public bool OffersDecisions { get; init; }

    /// <summary>
    /// Whether the owner's start of a large goal that is not plan first is answered with the harness's offer to plan it first (2026-12-11,
    /// <see cref="Goals.PlanOffer"/>), asked each time a goal starts. The Host gives the owner's setting, on until turned off; null, as for
    /// a Kernel nobody configured, a goal starts as it is given.
    /// </summary>
    public Func<bool>? OffersPlanFirst { get; init; }

    /// <summary>
    /// Whether the owner's setting "Approval cards" is Small (the owner's decision of 2026-12-13): a question may then be approved from the
    /// small card, its answer listing truthfully the fields it showed in full, fewer than all; read each time a question is asked. The Host
    /// gives the owner's setting, Small until they choose Full; null, as for a Kernel nobody configured, every field must be shown first.
    /// </summary>
    public Func<bool>? SmallApprovals { get; init; }

    /// <summary>
    /// Whether the model is given the entries kept about the owner, in <c>&lt;owner_preferences&gt;</c> (owner memory of 2026-12-12): on
    /// until the owner turns it off in Settings, Memories. Off, no request of the turn carries them and a model's write about the owner is
    /// refused, asking nobody; the entries are kept.
    /// </summary>
    public bool OwnerMemory { get; init; } = true;

    /// <summary>Whether the model is given what is kept about the folder, in <c>&lt;memory&gt;</c>; off, a model's write about it is refused too.</summary>
    public bool FolderMemory { get; init; } = true;

    /// <summary>
    /// Whether the model is shown every tool of the catalog whatever the session has had (row D-P8-102): for the tests of a tool's own
    /// rules, written before the list followed the session's goal. Off, as the Host always leaves it, a plain chat is shown the smaller
    /// list. A hidden tool is refused before it runs, so this widens nothing the policy and the tool's own checks decide.
    /// </summary>
    internal bool ShowsEveryTool { get; init; }

    /// <summary>The highest tier a turn's calls run in: T1 for an explore subagent (plan revision 52, T3); no cap otherwise.</summary>
    public Domain.Containment.ContainmentTier MaxTier { get; init; } = Domain.Containment.ContainmentTier.HostControl;

    /// <summary>
    /// The highest output limit a session asks for, whatever its profile allows (audit 2026-12-02 G5): room for a file of several
    /// hundred lines and the reasoning before it, while a request's reservation under a goal, and a child's token limit, stay
    /// workable. A profile that allows less is asked for less. Since row D-P8-105 (the owner's "65k it is", 2026-12-04) it is 65,536,
    /// which only a profile with an <see cref="Domain.Providers.ProviderProfile.OutputCeiling"/> reaches; every other profile keeps
    /// <see cref="UsualOutputCeiling"/>. The context compiler plans against its floor and sends the room left (D-P8-95), so a higher
    /// ceiling costs no context.
    /// </summary>
    public const int MaxOutputTokensCeiling = 65_536;

    /// <summary>The ceiling of a profile that states no ceiling of its own: 32,768, as before row D-P8-105.</summary>
    public const int UsualOutputCeiling = 32_768;

    /// <summary>The output limit a profile with <paramref name="profile"/>'s limits is given: its own, at most its ceiling and the absolute one.</summary>
    public static int OutputLimitOf(Domain.Providers.ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return Math.Min(profile.MaxOutputTokens, Math.Min(profile.OutputCeiling ?? UsualOutputCeiling, MaxOutputTokensCeiling));
    }

    /// <summary>
    /// The most tokens one answer may have, reasoning included. The Host sets it from the provider profile, at most
    /// <see cref="MaxOutputTokensCeiling"/>; the value here is for a Kernel that no provider configured.
    /// </summary>
    public int MaxOutputTokens { get; init; } = 8_192;

    /// <summary>
    /// The reasoning effort asked for. The Host gives every session of a real provider the session's choice, else its profile's,
    /// else high (audit 2026-12-02, P11); this default stays medium for what is not such a session, so that the recorded requests of
    /// the replay fixtures keep their digests.
    /// </summary>
    public ModelEffort Effort { get; init; } = ModelEffort.Medium;

    /// <summary>
    /// The effort of a decision card's request (2026-12-11): three short fields wait on no long reasoning, so the least the session's model
    /// takes, which the Host sets for each model; low where nothing sets it.
    /// </summary>
    public ModelEffort OfferEffort { get; init; } = ModelEffort.Low;

    /// <summary>
    /// The longest a decision card's request may take (2026-12-11), while the turn still shows as running: past it the request is cancelled,
    /// no card is made, the answer stands and the turn ends.
    /// </summary>
    public TimeSpan OfferLimit { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>How long a ticket is good for.</summary>
    public TimeSpan TicketLifetime { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Only for isolating a failed offline regression on a disposable machine.</summary>
    public Action<Exception>? OfflineTrace { get; init; }

    /// <summary>What the context compiler is told about the model: its window and the shares of it to work within.</summary>
    public CompilerOptions Context { get; init; } = new(WindowTokens: ContextBudget.LargeWindowTokens);

    /// <summary>
    /// Whether a session calibrates its token estimates against the usage its provider reports (P5.4 contract 10; plan
    /// revision 65, design notes C3). Off, the factor is <see cref="CompilerOptions.Calibration"/>
    /// of <see cref="Context"/>; on, the session's own factor takes its place, and that option must be 1. The Host switches it
    /// on with its choice of a real provider: a scripted model's usage is made up.
    /// </summary>
    public bool CalibrateTokens { get; init; }

    /// <summary>The provider profile the requests go to; part of the configuration key.</summary>
    public string ModelProfile { get; init; } = "default";

    /// <summary>The model the requests go to; part of the configuration key.</summary>
    public string Model { get; init; } = string.Empty;

    /// <summary>
    /// The profile every request of the session is sent with (P5.4 contract 1; plan revision 61, C1). It is not yet part
    /// of the configuration key: that still takes <see cref="ModelProfile"/> and <see cref="Model"/>, which the Host sets from
    /// the profile it chooses (P5 brief step 11; plan revision 65, C6).
    /// </summary>
    public Ag1.Domain.Providers.ProviderProfile Provider { get; init; } = Ag1.Domain.Providers.ProviderProfile.LocalDefault;

    /// <summary>The highest agents limit an owner may set (parallel subagents of 2026-12-03).</summary>
    public const int MaxAgents = 16;

    /// <summary>
    /// How many subagents of one step may run at the same time (parallel subagents of 2026-12-03), 1 to <see cref="MaxAgents"/>. At 1
    /// the calls of an answer run one after the other, exactly as before parallel steps. The Host sets it from the owner's setting
    /// and gives a session of a self-hosted model 1; the value here is for a Kernel nobody configured.
    /// </summary>
    public int Agents { get; init; } = 1;

    /// <summary>
    /// Whether the turn runs as an Ultra orchestration (parallel subagents of 2026-12-03): scouts, a plan of work items with their claims,
    /// builders in parallel, a fresh check of each item, and the parent's report. The Host sets it only for a cloud model the catalog
    /// marks as able; a session of a self-hosted model never runs one, whatever this says.
    /// </summary>
    public bool Ultra { get; init; }

    /// <summary>The agents a step may run at once: <see cref="Agents"/> within its bounds, and 1 for a self-hosted model.</summary>
    public int AgentsInForce => Provider.SelfHosted ? 1 : Math.Clamp(Agents, 1, MaxAgents);

    /// <summary>Whether this turn is an Ultra orchestration: asked for, and never for a self-hosted model.</summary>
    public bool UltraInForce => Ultra && !Provider.SelfHosted;
    /// <summary>
    /// How much of the window the session works in (context pass 2B): Auto, a fixed mode or a ceiling the owner gave. The Host sets it
    /// for every session, Auto unless the owner chose otherwise; null keeps the profile's own budget, for embedders that set none. It is
    /// not part of the configuration key: changing it never discards what the provider has cached.
    /// </summary>
    public Ag1.Kernel.Context.Working.WorkingSetting? Working { get; init; }

    /// <summary>
    /// What the provider's prompt cache is, from the catalog when the Host knows it; null for the facts the provider's kind implies
    /// (<see cref="Ag1.Kernel.Context.Working.PromptCacheFacts.For"/>).
    /// </summary>
    public Ag1.Kernel.Context.Working.PromptCacheFacts? PromptCache { get; init; }

    /// <summary>The prompt cache facts in force.</summary>
    public Ag1.Kernel.Context.Working.PromptCacheFacts CacheFacts => PromptCache ?? Ag1.Kernel.Context.Working.PromptCacheFacts.For(Provider);

    /// <summary>
    /// The provider, model and price each request's usage is recorded with (the cost meter of 2026-12-03); null records none, as for a
    /// Kernel no real provider configured.
    /// </summary>
    public Ag1.Domain.Providers.Pricing.MeteredModel? Metered { get; init; }

    /// <summary>
    /// The project's standing instructions the session's next turn is sent with (project instructions of 2026-12-10): read by the Host
    /// from the workspace before each turn, with the options it gives the turn, and null when there are none or the owner turned them
    /// off. Every request of a turn carries what the turn started with, and a subagent the turn starts carries the same. They are part
    /// of the configuration key: another text is another head, so the next turn compiles under a new key and the journal records it.
    /// </summary>
    public ProjectInstructions? Instructions { get; init; }

    /// <summary>These options with the instructions of <paramref name="file"/>, as the Host read it; none when it is null or gives the model nothing.</summary>
    public KernelOptions WithInstructions(InstructionsFile? file) => this with { Instructions = file?.Loaded };

    /// <summary>
    /// The skills the owner installed and enabled, as the Host found them before the turn (skills of 2026-12-10); null for a session that
    /// is given none: a subagent's, or any session of a Host without skills. Not part of the configuration key: they are listed in the
    /// tail, so another set changes no head.
    /// </summary>
    public Skills.SkillShelf? Skills { get; init; }

    /// <summary>What words a message for the model when it is first produced. A build has one; tests put another in its place to stand for a later build.</summary>
    internal IFormRenderer Renderer { get; init; } = FormRenderer.Default;
}
