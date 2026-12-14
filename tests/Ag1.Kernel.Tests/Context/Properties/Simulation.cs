using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Testing;
using Ag1.Tools.Catalog;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>
/// A session driven through the real assembler, its form store and the recorded renderers, the way the turn loop drives it, with
/// the journal's part played by applying every event it produces to the session's record and every byte to a blob store in memory.
/// It notes every request it sends and, for every answer, the request it answered.
/// </summary>
internal sealed class Simulation
{
    private static readonly byte[] BoundaryKey = [.. Enumerable.Range(1, 32).Select(static value => (byte)value)];

    private readonly SequentialIdSource _ids = new(1_000);
    private readonly IToolCatalog _catalog;
    private readonly IReadOnlySet<string>? _hidden;
    private readonly Dictionary<long, ModelRequest> _answered = [];
    private int _turns;
    private int _request;
    private TurnId _turn;

    public Simulation(KernelOptions options, IToolCatalog? catalog = null)
    {
        _catalog = catalog ?? ToolCatalog.CreateDefault();

        // Of the default catalog the session is shown the largest list a session is (2026-12-10): a goal at work's. A tool offered only
        // with a connection is withheld, as for a session with none; submit_summary is never in the list; submit_plan is shown only
        // while a goal is planned, when web_download is not.
        _hidden = catalog is null
            ? new HashSet<string>([.. OfferedCatalog.GitHubTools, .. OfferedCatalog.McpTools, .. OfferedCatalog.PreviewTools, KernelTools.SubmitSummary, KernelTools.SubmitPlan], StringComparer.Ordinal)
            : null;
        Options = options;
        Record.Apply(new SessionCreated(WorkspaceId.New(_ids), new PolicyRevision(Sha256Digest.Compute("policy"u8)), SessionMode.Interactive));
        Assembler = New(options);
    }

    public static KernelOptions OptionsFor(int window, int output, ProviderProtocol protocol) =>
        new(BoundaryKey)
        {
            Context = new CompilerOptions(window),
            MaxOutputTokens = output,
            Provider = protocol == ProviderProtocol.Anthropic ? ProviderProfile.AnthropicDefault : ProviderProfile.LocalDefault,
        };

    /// <summary>The options of a chat-wire profile whose provider requires every earlier answer's reasoning back (provider setup of 2026-12-03).</summary>
    public static KernelOptions ReplayingOptionsFor(int window, int output) =>
        OptionsFor(window, output, ProviderProtocol.OpenAiCompat) with { Provider = Replaying };

    /// <summary>A chat-wire profile that requires reasoning_content back whenever tools are offered, as DeepSeek documents.</summary>
    public static ProviderProfile Replaying { get; } = ProviderProfile.LocalDefault with
    {
        Id = "replaying",
        Reasoning = new ReasoningWire("reasoning_effort", ["low", "high"], ReasoningReplay.ReasoningContentWithTools),
    };

    /// <summary>What the provider counts for a request it is sent; null for a made-up count of 1 (audit 2026-12-02, V13).</summary>
    public Func<ModelRequest, int>? Counter { get; set; }

    /// <summary>Whether the provider reports reading half of each request from its cache (context pass 2B).</summary>
    public bool Caches { get; set; }

    /// <summary>The clock the journal stamps requests with: the scheduler judges the provider's cache cold by it (context pass 2B).</summary>
    public DateTimeOffset Now { get; private set; } = new(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The number of the request the turn compiles next.</summary>
    public int NextRequest => _request + 1;

    /// <summary>Lets <paramref name="time"/> pass.</summary>
    public void Advance(TimeSpan time) => Now += time;

    /// <summary>
    /// Compiles the next request of the turn as the turn loop does, under the rewrite scheduler (context pass 2B): planned, the guard, a
    /// compaction as the last resort.
    /// </summary>
    public Task<CompiledContext> CompileScheduledAsync(ContextTail tail) =>
        Kernel.Turns.ScheduledCompile.RunAsync(
            NextRequest,
            Now,
            Record,
            Options,
            plan => Task.FromResult(Assembler.Compile(tail, Options.MaxOutputTokens, Options.Effort, _turn, NextRequest, plan)),
            _ => Task.FromResult(Compact(Math.Min(20_000, Options.Context.WindowTokens / 4))));

    /// <summary>The request each recorded answer answered, with what it was compiled to: the last compiled request that was sent.</summary>
    public CompiledContext? LastSent { get; private set; }

    public SessionRecord Record { get; } = new(new SessionId(77));

    public MemoryBlobs Blobs { get; } = new();

    public KernelOptions Options { get; private set; }

    public ContextAssembler Assembler { get; private set; }

    /// <summary>Every request sent, in order.</summary>
    public List<ModelRequest> Sent { get; } = [];

    /// <summary>The request each recorded answer was written after, by the answer's position.</summary>
    public IReadOnlyDictionary<long, ModelRequest> Answered => _answered;

    /// <summary>Every answer as it was written, in its canonical bytes, with its position.</summary>
    public List<(string Bytes, long Seq)> Answers { get; } = [];

    /// <summary>A new turn with <paramref name="prompt"/>.</summary>
    public void Prompt(string prompt)
    {
        _turn = new TurnId((UInt128)(++_turns));
        _request = 0;
        Record.Apply(new TurnStarted(_turn, Sha256Digest.Compute("p"u8), 1, Assembler.ToolSurface, Record.PolicyRevision));
        Assembler.AddPrompt(prompt);
        RecordNew();
    }

    /// <summary>Compiles the next request of the turn under <paramref name="tail"/>, without sending it.</summary>
    public CompiledContext Compile(ContextTail tail) => Assembler.Compile(tail, Options.MaxOutputTokens, Options.Effort, _turn, _request + 1);

    /// <summary>Stores and applies what the request needs, and sends it.</summary>
    public void Send(CompiledContext compiled)
    {
        foreach (byte[] blob in compiled.Pending.Blobs)
        {
            Blobs.Put(blob);
        }

        compiled.Pending.MarkStored();
        foreach (EventPayload payload in compiled.Events)
        {
            Record.Apply(payload);
        }

        Record.Apply(new TurnModelRequested(_turn, ++_request, compiled.Digest), Now);
        Assembler.MarkSent();
        Sent.Add(compiled.Request);
        LastSent = compiled;
    }

    /// <summary>Records the answer to the request sent last, and a result for each of its calls.</summary>
    public void Answer(AssistantMessage answer, IReadOnlyList<ToolCallBlock> calls, Func<ToolCallBlock, (string Content, bool Error)> result)
    {
        int input = Counter?.Invoke(Sent[^1]) ?? 1;
        Record.Apply(new TurnModelResponded(_turn, _request, Sha256Digest.Compute("r"u8), 1, input, 1, calls.Count > 0 ? StopReason.ToolUse : StopReason.EndTurn, Caches && input > 1 ? input / 2 : null, LastSent?.Compiled.Stats.EstimatedTokens));
        Assembler.AddAnswer(_turn, answer);
        _answered[Assembler.Count] = Sent[^1];
        Answers.Add((Convert.ToBase64String(ModelCodec.EncodeMessage(answer)), Assembler.Count));
        RecordNew();
        foreach (ToolCallBlock call in calls)
        {
            (string content, bool error) = result(call);
            // A read of a skill that succeeded is given in the skill's own frame, as the resolver gives it (skills of 2026-12-10).
            bool skill = !error && string.Equals(call.Name, "read", StringComparison.Ordinal) && call.ArgumentsText.Contains("\"skill:", StringComparison.Ordinal);
            Assembler.AddToolResult(call.Id, new ToolResult(skill ? Kernel.Skills.SkillFrame.Source : Envelope.ToolSource(call.Name), OperationId.New(_ids), content, error)
            {
                Tool = call.Name,
                BudgetBytes = string.Equals(call.Name, "read", StringComparison.Ordinal) ? 56 * 1024 : 8 * 1024,
                Receipt = Sha256Digest.Compute(System.Text.Encoding.UTF8.GetBytes(content)),
            });
            RecordNew();
        }
    }

    public void EndTurn() => Record.Apply(new TurnEnded(_turn, TurnOutcome.EndTurn));

    /// <summary>The turn fails where it stands: what was recorded stays, and a request compiled and not sent is lost.</summary>
    public void FailTurn() => Record.Apply(new TurnEnded(_turn, TurnOutcome.Failed));

    /// <summary>
    /// The session closed and opened again as the Host opens it (SessionActor.RebuildAsync with cold set): the conversation read back by
    /// <see cref="HistoryBuilder"/> from the record and the stored bytes, the admitted prefix as it counts it. The summary is carried over
    /// as <c>Compactor.LoadAsync</c> would read it back: this simulation's summaries have no artifact on the shelf to read.
    /// </summary>
    public async Task ReopenAsync()
    {
        CompactionSummary? summary = Assembler.Summary;
        var reopened = new ContextAssembler(Record, _catalog, _ids, Options, cold: true, _hidden);
        var ports = new KernelPorts(null!, null!, Blobs, null!, null!, _catalog, TimeProvider.System, _ids);
        await HistoryBuilder.RebuildAsync(Record, reopened, new ToolResultResolver(Record, _catalog, Blobs), ports, Options.Renderer, CancellationToken.None);
        reopened.UseSummary(summary);
        Assembler = reopened;
    }

    /// <summary>
    /// A compaction up to the cut that keeps <paramref name="keep"/> tokens, activated as the Compactor activates it: its event and
    /// its rebase, and the summary in the assembler. False when nothing would be summarised.
    /// </summary>
    public bool Compact(int keep)
    {
        long cut = Assembler.Compaction.CutFor(keep);
        if (cut < 1 || cut <= (Record.Compaction?.CutSeq ?? 0))
        {
            return false;
        }

        var summary = ArtifactId.New(_ids);
        long? pinned = Assembler.Compaction.PinnedFor(cut);
        Record.Apply(new CompactionActivated(CompactionId.New(_ids), summary, cut, cut + 1, pinned));
        Record.Apply(new ContextRebased(_turn, _request + 1, RebaseReason.CompactionActivated, 0, 100, 10));
        Assembler.UseSummary(new CompactionSummary(TypedId.Format(summary), cut, "objective: the work so far\n", Checkpoint: false, pinned));
        return true;
    }

    /// <summary>Starts again from the record and the stored bytes alone, under <paramref name="options"/>: a restart, or a new configuration.</summary>
    public async Task RestartAsync(KernelOptions options)
    {
        Options = options;
        Assembler = await RebuiltAsync(options, Assembler.Admitted, Assembler.Summary);
    }

    /// <summary>An assembler rebuilt from the record and the stored bytes alone, as a restart builds it.</summary>
    public async Task<ContextAssembler> RebuiltAsync(KernelOptions options, int admitted, CompactionSummary? summary)
    {
        ContextAssembler rebuilt = New(options);
        StoredConversation stored = await RecordedHistory.LoadAsync(Record, Blobs, CancellationToken.None);
        rebuilt.Load(stored);
        rebuilt.Admit(admitted);
        rebuilt.UseSummary(summary);
        return rebuilt;
    }

    private ContextAssembler New(KernelOptions options) => new(Record, _catalog, _ids, options, cold: false, _hidden);

    private void RecordNew()
    {
        PendingRecords pending = Assembler.TakeUnrecorded(_turn);
        foreach (byte[] blob in pending.Blobs)
        {
            Blobs.Put(blob);
        }

        pending.MarkStored();
        foreach (EventPayload payload in pending.Artifacts.Concat(pending.Recorded))
        {
            Record.Apply(payload);
        }
    }
}
