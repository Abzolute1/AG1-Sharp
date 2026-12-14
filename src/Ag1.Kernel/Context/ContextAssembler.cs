using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Context.Working;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Context;

/// <summary>
/// Builds every model request of one session from three regions (design spec §7.12.1): the stable head
/// (system prompt and tool definitions, and the project's standing instructions when the session has them), the history projection,
/// and the request-local tail. It holds the
/// session's branch — each message exactly as it was written — and has the context compiler project it for
/// each request under the session's durable ledger, so what the model is sent is a working set over the
/// journal and never the journal itself (§7.12).
/// </summary>
/// <remarks>
/// A message is worded once, when it is produced, and is recorded then: <see cref="TakeUnrecorded"/> returns
/// its bytes and the events that name them, to be stored and journaled before anything else happens. A
/// compile is refused while a message is unrecorded, so no request can show a byte the journal does not name
/// (CV-8). A message, a form or a marker that is stored is only ever read back. Nothing here reads a clock, a
/// random value or a file. What a compile decides takes effect only when the journal has accepted it: the
/// ledger this class compiles under is the one in the session's record, so a restart compiles the same
/// projection (CV-5).
/// </remarks>
internal sealed class ContextAssembler
{
    private static readonly Dictionary<long, Rung> NoLedger = [];

    private readonly SessionRecord _record;
    private readonly Dictionary<string, int> _budgets;
    private IReadOnlyList<ToolDefinition> _tools = [];
    private byte[] _encodedTools = [];
    private Sha256Digest _toolsDigest;
    private int _headBytes;
    private int _headUnits;
    private long[] _headParts = [];
    private readonly string? _instructions;
    private readonly Sha256Digest? _instructionsDigest;
    private readonly string _boundary;
    private readonly KernelOptions _options;
    private readonly IFormRenderer _renderer;
    private readonly IToolCatalog _catalog;
    private readonly ArtifactLinker _linker;
    private readonly FormStore _store = new();
    private readonly List<BranchItem> _branch = [];
    private ContextBudget _budget;
    private Sha256Digest _key;
    private readonly Dictionary<long, Origin> _origins = [];
    private readonly HashSet<Sha256Digest> _held = [];
    private CompactionSummary? _summary;
    private Projected? _sentTail;
    private Projected? _compiledTail;
    private int _linked;
    private int _admitted;

    /// <summary>Creates the assembler of one session, with an empty branch.</summary>
    /// <param name="record">The session's record: its ledger, its configuration key, its recorded messages and its artifacts.</param>
    /// <param name="catalog">The tools offered to the model.</param>
    /// <param name="ids">Where the identifiers of new artifacts come from.</param>
    /// <param name="options">The kernel's settings.</param>
    /// <param name="cold">Whether the session was opened from the journal and has sent no request since.</param>
    /// <param name="hidden">The catalog's tools the model is not shown (row D-P8-102); none when null.</param>
    public ContextAssembler(SessionRecord record, IToolCatalog catalog, IIdSource ids, KernelOptions options, bool cold, IReadOnlySet<string>? hidden = null)
    {
        _record = record;
        _catalog = catalog;
        _budgets = catalog.Entries.ToDictionary(static entry => entry.Name, static entry => entry.ResultBudgetBytes, StringComparer.Ordinal);
        _boundary = Boundary.For(options.BoundaryKey.Span, record.SessionId);
        // The project's instructions stand in the head after the system prompt (2026-12-10): counted, stored and sent with it.
        _instructions = options.Instructions?.Framed();
        _instructionsDigest = _instructions is null ? null : ModelCodec.SystemDigest(_instructions);
        Hidden = ShownTools.Nothing;
        Shows(hidden ?? ShownTools.Nothing);
        _options = options;
        (_budget, _key, _) = Calibration.Choose(options, _toolsDigest, record);
        _renderer = options.Renderer;
        _linker = new ArtifactLinker(record, catalog, ids);
        Cold = cold;
    }

    /// <summary>The digest of the tool definitions offered to the model.</summary>
    public Sha256Digest ToolSurface => _toolsDigest;

    /// <summary>The catalog's tools the model is not shown, and whose calls are refused with the reason (row D-P8-102).</summary>
    public IReadOnlySet<string> Hidden { get; private set; }

    /// <summary>
    /// Shows the model the catalog's tools but <paramref name="hidden"/> from the next compile on (2026-12-11): the head's tool definitions
    /// are worded again, and so is the configuration key, so the next request rewrites the conversation once under the new head, as a
    /// change of model does. A turn does this only when its goal's plan is accepted within it (<see cref="ShownTools.AfterAcceptance"/>).
    /// </summary>
    public void Show(IReadOnlySet<string> hidden)
    {
        ArgumentNullException.ThrowIfNull(hidden);
        if (!ShownTools.Same(hidden, Hidden))
        {
            Shows(hidden);
        }
    }

    /// <summary>The head's tool definitions, and what the head counts, for the tools but <paramref name="hidden"/>.</summary>
    private void Shows(IReadOnlySet<string> hidden)
    {
        Hidden = hidden;
        _tools = [.. _catalog.Entries.Where(entry => !Hidden.Contains(entry.Name)).Select(static entry => entry.ToDefinition())];
        _encodedTools = ModelCodec.EncodeTools(_tools);
        _toolsDigest = Sha256Digest.Compute(_encodedTools);
        _headBytes = Encoding.UTF8.GetByteCount(SystemPrompt.Text) + _encodedTools.Length + (_instructions is null ? 0 : Encoding.UTF8.GetByteCount(_instructions));
        _headUnits = SystemPrompt.Text.Length + Encoding.UTF8.GetCharCount(_encodedTools) + (_instructions?.Length ?? 0);
        _headParts = ContextParts.Head(_tools, _encodedTools, _instructions?.Length ?? 0);
    }

    /// <summary>The configuration key this assembler compiles under: the one of its last compile, which its calibration can change.</summary>
    public Sha256Digest Key => _key;

    /// <summary>How many messages the conversation holds.</summary>
    public int Count => _branch.Count;

    /// <summary>Whether the session was opened from the journal and no request has been sent since.</summary>
    public bool Cold { get; private set; }

    private long NextSeq => _branch.Count + 1;

    /// <summary>
    /// Appends the user's message of a new turn, each file attached to it in the envelope of a <c>read</c> result (2026-12-03), and each
    /// image the Host stored for it as an image of the message, by reference (images of 2026-12-04).
    /// </summary>
    public void AddPrompt(string prompt)
    {
        (string text, IReadOnlyList<AttachedImage> images) = AttachedImageBlocks.Split(prompt);
        var message = new UserMessage(AttachedFiles.Enveloped(Skills.SkillPrompt.Framed(text, _options.Skills is not null), _boundary, _catalog), images.Count == 0 ? null : [.. images.Select(static image => image.Image)]);
        Projected written = _store.Add(NextSeq, Rung.Verbatim, Projected.Written(message));
        _branch.Add(new UserItem(NextSeq, (UserMessage)written.Message!));
    }

    /// <summary>
    /// Appends an answer of the model in <paramref name="turn"/>, as it was worded when its response completed, with the output tokens the
    /// provider counted for that response when it reported them (audit 2026-12-02, V8).
    /// </summary>
    public void AddAssistant(TurnId turn, AssistantMessage message, int? outputTokens = null)
    {
        Projected written = _store.Add(NextSeq, Rung.Verbatim, Projected.Written(message));
        _origins[NextSeq] = new Origin(turn, Content: null, File: null);
        _branch.Add(new AssistantItem(NextSeq, (AssistantMessage)written.Message!) { OutputTokens = outputTokens > 0 ? outputTokens : null });
    }

    /// <summary>
    /// Appends the answer to the request compiled last, after the tail that request sent (audit 2026-12-02, V1): the tail joins the
    /// conversation as the very form that was stored as the request's part, so every later request shows the answer after exactly
    /// what the model saw. The tail was the request's last message, so it counts as sent.
    /// </summary>
    public void AddAnswer(TurnId turn, AssistantMessage message, int? outputTokens = null)
    {
        if (_sentTail is { Message: TailMessage tail } sent)
        {
            bool admitted = _admitted == _branch.Count;
            _store.Add(NextSeq, Rung.Verbatim, sent);
            _branch.Add(new TailItem(NextSeq, tail));
            _admitted += admitted ? 1 : 0;
            _sentTail = null;
        }

        AddAssistant(turn, message, outputTokens);
    }

    /// <summary>
    /// Appends the result of a tool call. Its text is put inside the envelope here, once: the envelope names
    /// where the text came from and the operation that produced it (SI-06), and the message that results is
    /// what the model is sent from now on.
    /// </summary>
    public void AddToolResult(string toolCallId, ToolResult result)
    {
        ToolResultMessage message = _renderer.Result(toolCallId, result.Source, result.OperationId, result.Content, result.IsError, _boundary);
        if (result.Images.Count > 0)
        {
            // A picture rides with its result by reference, written into the conversation once with it (row D-P8-106).
            message = message with { Images = result.Images };
        }

        Projected written = _store.Add(NextSeq, Rung.Verbatim, Projected.Written(message));
        _origins[NextSeq] = new Origin(Turn: null, result.Receipt is null ? null : result.Content, result.File);
        _branch.Add(new ResultItem(NextSeq, (ToolResultMessage)written.Message!, result.Tool, result.OperationId, Encoding.UTF8.GetByteCount(result.Content), result.BudgetBytes));
    }

    /// <summary>
    /// Takes the message that was added last out again: the journal did not accept it. An answer goes with the tail that was added
    /// before it, which was not recorded either.
    /// </summary>
    public void DropLast()
    {
        BranchItem last = _branch[^1];
        _branch.RemoveAt(_branch.Count - 1);
        _origins.Remove(last.Seq);
        _store.Remove(last.Seq);
        if (last is AssistantItem && _branch.Count > _record.Messages.Count && _branch[^1] is TailItem)
        {
            _store.Remove(_branch[^1].Seq);
            _branch.RemoveAt(_branch.Count - 1);
            _admitted = Math.Min(_admitted, _branch.Count);
        }

        _linked = Math.Min(_linked, _branch.Count);
    }

    /// <summary>
    /// Takes in the recorded part of the conversation as the blob store holds it: every message as it was
    /// written, the forms the ledger put in their places, and the markers. Nothing of it is worded here.
    /// </summary>
    public void Load(StoredConversation stored)
    {
        foreach (StoredMessage one in stored.Messages)
        {
            _store.Add(one.Seq, Rung.Verbatim, Projected.Stored(one.Message, one.Digest, one.Bytes));
            _held.Add(one.Digest);
            if (one.Reduced is { } form)
            {
                _store.Add(one.Seq, form.Rung, Projected.Stored(form.Message, form.Digest, form.Bytes));
                _held.Add(form.Digest);
            }

            _branch.Add(one.Message switch
            {
                UserMessage user => new UserItem(one.Seq, user),
                TailMessage tail => new TailItem(one.Seq, tail),
                AssistantMessage answer => _linker.Link(new AssistantItem(one.Seq, answer) { OutputTokens = _record.Context.OutputTokens(one.Seq) }, turn: null, new PendingRecords(_held)),
                ToolResultMessage result => Recorded(one.Seq, result, one.Artifacts.FirstOrDefault(static artifact => artifact is { Record.Kind: ArtifactKind.Result })),
                _ => throw new InvalidOperationException("The journal holds a message of a kind this build does not know."),
            });
        }

        foreach (StoredMarker marker in stored.Markers)
        {
            _store.AddMarker(marker.Record.Kind, marker.Record.BeforeSeq, marker.Record.State, Projected.Stored(marker.Message, marker.Record.Digest, marker.Bytes));
            _held.Add(marker.Record.Digest);
        }

        _linked = _branch.Count;
    }

    /// <summary>A request left when the conversation held <paramref name="messages"/> messages: those are the admitted prefix.</summary>
    public void Admit(int messages) => _admitted = messages;

    /// <summary>How many messages, from the start of the conversation, an earlier request has sent.</summary>
    public int Admitted => _admitted;

    /// <summary>The request that was compiled last has been journaled and recorded as sent by this process.</summary>
    public void MarkSent()
    {
        _admitted = _branch.Count;
        _sentTail = _compiledTail;
        Cold = false;
    }

    /// <summary>
    /// What the journal must be given for the messages that were added since it last recorded any: their
    /// artifacts, the replay boundary when this is where a session's recording begins, and the messages
    /// themselves by position and digest — with the bytes to store first. Empty when everything is recorded.
    /// </summary>
    public PendingRecords TakeUnrecorded(TurnId turn)
    {
        var pending = new PendingRecords(_held);
        LinkArtifacts(pending);
        RecordedMessage[] joining =
        [
            .. _branch.Skip(_record.Messages.Count).Select(item =>
            {
                Projected written = _store.Get(item, Rung.Verbatim, _renderer, _boundary);
                pending.Add(written);
                return new RecordedMessage(item.Seq, written.Encoded.Digest, written.Encoded.Bytes);
            }),
        ];
        if (joining.Length == 0)
        {
            return pending;
        }

        // A session that made requests before anything of it was recorded: this is where its replay begins.
        int requestsBefore = _record.Turns.Sum(static earlier => earlier.RequestsSent);
        if (_record.Messages.Count == 0 && requestsBefore > 0)
        {
            pending.Recorded.Add(new ContextMigrated(turn, requestsBefore));
        }

        pending.Recorded.AddRange(joining.Chunk(ContextRecorded.MaxEntries).Select(chunk => new ContextRecorded(turn, chunk)));
        return pending;
    }

    /// <summary>
    /// The summary of the session's activated compaction, which stands for the messages at R7 from the next compile on
    /// (plan revision 48, C1, C10): after the activation, only this in-memory reference changes.
    /// </summary>
    public void UseSummary(CompactionSummary? summary) => _summary = summary;

    /// <summary>The summary the next compile projects; null when there is none.</summary>
    public CompactionSummary? Summary => _summary;

    /// <summary>What a summarising compaction asks of this conversation (plan revision 48, C5, C7, C8).</summary>
    public CompactionView Compaction => new(_branch, _record, _budget, _store, _renderer, _boundary, () => _summary);

    /// <summary>
    /// Compiles request <paramref name="number"/> of <paramref name="turn"/>: head, the projected history, and <paramref name="tail"/> as the
    /// last message, under the working memory in force and what the rewrite scheduler's <paramref name="plan"/> allows (context pass 2B); with
    /// no plan, any compile over its ceiling reduces, as before the scheduler.
    /// </summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.ContextBranchInvalid"/>: a message of the conversation is not recorded yet.</exception>
    public CompiledContext Compile(ContextTail tail, int maxOutputTokens, ModelEffort effort, TurnId turn, int number, RewritePlan? plan = null)
    {
        if (_record.Messages.Count != _branch.Count)
        {
            throw new Ag1Exception(ErrorCodes.ContextBranchInvalid, $"The conversation holds {_branch.Count} messages and {_record.Messages.Count} are recorded; a request is compiled only from recorded messages.");
        }

        // The factor the token estimates are multiplied by, and with it the profile's budget and the key (P5.4 contract 10). The key is the
        // profile's: the working memory is not part of it (context pass 2B), so choosing another never discards the provider's cache.
        (ContextBudget profile, _key, int? calibrated) = Calibration.Choose(_options, _toolsDigest, _record);

        // A key other than the one the session's ledger was written under: nothing sent before can be kept.
        bool rekeyed = _record.ContextKey is { } known && known != _key;
        IReadOnlyList<(long Estimate, long Actual)>? pairs = _options.CalibrateTokens && !rekeyed && _record.ContextKey == _key ? _record.Estimates.Pairs : null;
        // The request is planned against the output floor and sent with what remains, up to the session's limit (row D-P8-95).
        int floor = WorkingMemory.FloorOf(maxOutputTokens);
        int margin = pairs is null ? WorkingMemory.DefaultMargin(_options.Context.WindowTokens) : WorkingMemory.MarginFrom(pairs, _options.Context.WindowTokens, floor);
        // A factor above 1 with no provider's count behind it is a prior (a seed): it never alone makes a request too large to send.
        decimal? unproven = _options.CalibrateTokens && !_record.Calibration.Proven && profile.Calibration > 1m ? profile.Calibration : null;
        int head = (unproven is null ? profile : profile with { Calibration = 1m }).EstimateTokens(_headUnits);
        WorkingChoice working = WorkingPolicy.Choose(_options with { MaxOutputTokens = floor }, _record.Working, profile, head, margin, number);
        _budget = profile.WithMarks(working.Ceiling, working.LowWater);
        WorkingMemory.RequireRoom(head, _budget, _options);
        var pending = new PendingRecords(_held);
        Projected last = _compiledTail = Projected.Written(_renderer.Tail(tail));
        int fixedTokens = _budget.EstimateTokens(_headUnits + last.Units);
        var memory = new WorkingMemory(_options.Context.WindowTokens, floor, _budget.Target, _budget.LowWater, margin) { Ceiling = maxOutputTokens };
        WireCounter wire = WireCounter.For(_options.Provider);
        var options = new CompileOptions(
            _budget, fixedTokens, _boundary, _admitted, Canonical: rekeyed, _store, _renderer, _summary, wire, ChangedFrom: rekeyed ? 0 : _record.Context.PendingRebase)
        {
            Live = wire.WritesChangedLines && last.Message is TailMessage live ? new LiveState(live, _headUnits) : null, // F: the live state as sent (LiveState).
            Room = wire.WritesChangedLines ? (long)memory.Window - memory.Output - memory.Margin : long.MaxValue, // States off the target: the whole fits the window.
            // The markers of the last compile stand while what they cover does (V16); a new key starts the ledger, and them, again.
            Markers = rekeyed ? [] : _record.Markers,
            Correction = rekeyed ? 0 : _record.Estimates.CorrectionFor(_key, _options.CalibrateTokens, _record.Context.PendingRebase, _budget.Calibration),
            KeepsReasoning = WireCounter.RequiresReasoning(_options.Provider),
            Permit = plan?.Permit ?? RewritePermit.Always,
            ArrivalLine = plan is { FitArrivals: true } ? (long)Math.Floor(memory.Trigger * plan.ArrivalScale) : int.MaxValue,
            SetAsideAll = plan is { SetAsideAll: true },
        };
        CompileResult result = ContextCompiler.Compile(WithLeases(), rekeyed ? Summarised() : _record.Ledger, options);
        _store.ForgetMarkersExcept([.. result.Markers.Select(static marker => marker.Form)]);

        (List<Sha256Digest> digests, long historyBytes) = Forms(result.Projection, result.SkillsKept, pending);
        pending.Add(last);
        AddHead(pending);
        digests.Add(last.Encoded.Digest);
        ModelMessage[] messages = [.. result.Projection, last.Message!];

        // The figure the gate decides by, without a factor that is only a prior; the request is sent with the room it leaves (D-P8-95).
        long figure = unproven is { } seeded ? (long)Math.Ceiling(result.Stats.InView / seeded) : result.Stats.InView;
        int limit = memory.LimitFor(figure);
        Sha256Digest messagesDigest = ModelCodec.MessagesDigest(digests);
        Sha256Digest requestDigest = Sha256Digest.Compute(ModelCodec.EncodeSummary(effort, limit, messages.Length, messagesDigest, SystemPrompt.Digest, _toolsDigest, _instructionsDigest));
        var stats = new ContextStats(result.Projection.Count, _headBytes, historyBytes, last.Encoded.Bytes, result.Stats.InView);
        var parts = new RequestParts(
            SystemPrompt.Digest,
            _toolsDigest,
            last.Encoded.Digest,
            limit,
            effort,
            [.. result.Markers.Select(static marker => new MarkerRecord(marker.Kind, marker.BeforeSeq, marker.Form.Encoded.Digest, marker.State))],
            InstructionsPart);
        List<EventPayload> events = new CompileEvents(_branch, _store, _renderer, _boundary, _record).Changes(turn, number, result, rekeyed ? (Cold ? RebaseReason.Resumed : RebaseReason.ConfigurationChanged) : null, _key, plan, pending);
        if (calibrated is { } factor)
        {
            events.Insert(0, new ContextCalibrated(turn, number, factor));
        }

        // The panel's figures add up to what the gate decides by: without a factor that is only a prior.
        ViewReport view = ViewBreakdown.Of(ContextParts.Fixed(_headParts, tail, result.Stats.LiveUnits ?? last.Units, last.Units), result.Stats, figure, memory, limit);
        events.Add(new ContextCompiled(turn, number, requestDigest, stats, CompileReporting.Report(result.Stats, _key, rekeyed, _record.Context.PendingRebase, working, view), parts));
        return new CompiledContext(new ModelRequest(SystemPrompt.Text, messages, _tools, limit, effort, _instructions), requestDigest, pending, events, result.Stats.ProtectedTokens)
        {
            Memory = memory,
            Result = result,
            Plan = plan,
            UnprovenFactor = unproven,
            MessagesDigest = messagesDigest,
        };
    }

    /// <summary>The project's instructions the request is sent with, as its parts name them; null when there are none.</summary>
    private InstructionsRecord? InstructionsPart => _options.Instructions is { } instructions && _instructionsDigest is { } digest
        ? new InstructionsRecord(instructions.File, digest, instructions.Bytes, instructions.Cut)
        : null;

    /// <summary>The head's stored parts: the system prompt, the tool definitions, and the project's instructions when there are any.</summary>
    private void AddHead(PendingRecords pending)
    {
        pending.Add(SystemPrompt.Digest, Encoding.UTF8.GetBytes(SystemPrompt.Text));
        pending.Add(_toolsDigest, _encodedTools);
        if (_instructions is not null && _instructionsDigest is { } digest)
        {
            pending.Add(digest, Encoding.UTF8.GetBytes(_instructions));
        }
    }

    /// <summary>The digests of the projection's stored forms, each added to <paramref name="pending"/>, and their bytes.</summary>
    private (List<Sha256Digest> Digests, long Bytes) Forms(IReadOnlyList<ModelMessage> projection, UserMessage? skillsKept, PendingRecords pending)
    {
        long bytes = 0;
        var digests = new List<Sha256Digest>(projection.Count + 1);
        foreach (ModelMessage message in projection)
        {
            Projected form = _store.Sent(message, skillsKept);
            pending.Add(form);
            digests.Add(form.Encoded.Digest);
            bytes += form.Encoded.Bytes;
        }

        return (digests, bytes);
    }

    /// <summary>
    /// The ledger a new key starts with: the messages of the activated compaction at R7, and nothing else. Under a new key the ledger starts
    /// again, but an activated compaction stands: its messages stay at R7 (audit 2026-12-02, V9).
    /// </summary>
    private Dictionary<long, Rung> Summarised() =>
        _record.Compaction is { } compaction
            ? _branch.Where(item => item.Seq <= compaction.CutSeq && item.Seq != _record.Context.Pinned).ToDictionary(static item => item.Seq, static _ => Rung.Summarised)
            : NoLedger;

    /// <summary>A recorded result as a branch item: with the artifact that was recorded for it, when one was.</summary>
    private ResultItem Recorded(long seq, ToolResultMessage message, StoredArtifact? artifact) => artifact is null
        ? _linker.Rehydrated(seq, message, _budgets.GetValueOrDefault("artifact", ToolResult.DefaultBudgetBytes))
            ?? new ResultItem(seq, message, Envelope.HarnessSource, OperationId: null, ContentBytes: 0, ToolResult.DefaultBudgetBytes)
        : ArtifactLinker.Attach(
            new ResultItem(seq, message, artifact.Record.Tool, artifact.Record.OperationId, (int)artifact.Record.Bytes, _budgets.GetValueOrDefault(artifact.Record.Tool, ToolResult.DefaultBudgetBytes)),
            artifact.Record,
            artifact.Text);

    /// <summary>
    /// The conversation with every result whose artifact is leased now marked so (P4.4 contract 6; revision 38, S2):
    /// the compiler keeps such results and their calls protected, newest first, within its lease budget.
    /// </summary>
    private List<BranchItem> WithLeases()
    {
        var leased = new HashSet<string>(_record.Shelf.ActiveLeases.Select(static lease => lease.ArtifactId.ToString()), StringComparer.Ordinal);
        return [.. _branch.Select(item => item is ResultItem { Stored: { } stored } result && result.Leased != leased.Contains(stored.ArtifactId)
            ? result with { Leased = !result.Leased }
            : item)];
    }

    /// <summary>Gives every message that arrived since the last look its artifact, where it can have one.</summary>
    private void LinkArtifacts(PendingRecords pending)
    {
        for (; _linked < _branch.Count; _linked++)
        {
            BranchItem item = _branch[_linked];
            if (!_origins.Remove(item.Seq, out Origin? origin))
            {
                continue;
            }

            BranchItem linked = item switch
            {
                ResultItem result => _linker.Link(result, origin.Content, origin.File, pending),
                AssistantItem answer => _linker.Link(answer, origin.Turn, pending),
                _ => item,
            };
            if (!ReferenceEquals(linked, item))
            {
                _branch[_linked] = linked;
                _store.Forget(item.Seq);
            }
        }
    }

    /// <summary>What a message that was just written came with, kept until its artifact has been looked for.</summary>
    private sealed record Origin(TurnId? Turn, string? Content, ResultSource? File);
}
