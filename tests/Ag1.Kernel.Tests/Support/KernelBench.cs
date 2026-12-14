using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Journal;
using Ag1.Kernel.Context;
using Ag1.Kernel.Sessions;
using Ag1.Testing;
using Ag1.Testing.Approvals;
using Ag1.Testing.Journals;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using Ag1.Tools.Catalog;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// A kernel wired to a real journal in a temporary directory and to the deterministic doubles: a scripted model,
/// a scripted tool host and a scripted approver. The test owns the clock and the identifier sequence.
/// </summary>
internal sealed class KernelBench : IAsyncDisposable
{
    private static readonly byte[] BoundaryKey = [.. Enumerable.Range(1, 32).Select(static value => (byte)value)];

    private readonly List<SessionActor> _sessions = [];
    private JournalWriter _writer;
    private JournalReader _reader;

    private KernelBench(TempJournal journal, JournalWriter writer, FakeModelProvider model)
    {
        Journal = journal;
        _writer = writer;
        _reader = journal.OpenReader();
        Model = model;
    }

    public TempJournal Journal { get; }

    public FakeModelProvider Model { get; private set; }

    public ScriptedToolHost Tools { get; } = new();

    public ScriptedApprovalPresenter Presenter { get; } = new();

    /// <summary>
    /// The kernel's settings. The scripted model answers in a few tokens, so a request asks for at most 4,096 of them: the target
    /// leaves the window room for that answer (audit 2026-12-02, V4), and a test's window then keeps the target it was chosen for.
    /// </summary>
    public KernelOptions Options { get; set; } = new(BoundaryKey) { MaxOutputTokens = 4_096 };

    /// <summary>
    /// Shows the model every tool whatever the session has had (row D-P8-102): for a test of a tool's own rules in a session with no goal,
    /// written before the list followed the goal. The Host never does this; a plain chat is shown the smaller list.
    /// </summary>
    public void ShowEveryTool() => Options = Options with { ShowsEveryTool = true };

    /// <summary>The writer the kernel appends through; a test may put a decorator in front of it.</summary>
    public Func<IJournalWriter, IJournalWriter> WrapWriter { get; set; } = static writer => writer;

    /// <summary>The blob store the kernel stores through; a test may put a decorator in front of it, a full disk.</summary>
    public Func<IBlobStore, IBlobStore> WrapBlobs { get; set; } = static blobs => blobs;

    public JournalReader Reader => _reader;

    public JournalWriter Writer => _writer;

    /// <summary>A model to use instead of the scripted one, for sessions started afterwards.</summary>
    public IModelProvider<ModelRequest, ModelEvent>? ModelOverride { get; set; }

    /// <summary>Told about the model's text as it arrives, for sessions started afterwards.</summary>
    public ISessionObserver? Observer { get; set; }

    /// <summary>The tool catalog of the build, for sessions started or opened afterwards.</summary>
    public IToolCatalog Catalog { get; set; } = ToolCatalog.CreateDefault();

    /// <summary>The Host's egress for tier T3, for sessions started or opened afterwards; none by default.</summary>
    public IEgressGate? Egress { get; set; }

    /// <summary>The owner's decisions a goal's start asks for (plan revision 45); none unless a test gives them.</summary>
    public IOwnerDecisions? Decisions { get; set; }

    /// <summary>The Kernel's clock, when not the journal's own fake clock; a <c>TimerWatch</c> over it, say.</summary>
    public TimeProvider? Time { get; set; }

    /// <summary>The Kernel's randomness: seed 42, so that a retry's delays are the ones AC-5.07 states.</summary>
    public IRandomSource Random { get; set; } = new SeededRandomSource(42);

    /// <summary>The exact token counter of a local server, for sessions started or opened afterwards; none by default.</summary>
    public ITokenCounter? Tokens { get; set; }

    /// <summary>The session's MCP servers, or null for none (plan revision 112, C11).</summary>
    public IMcpServers? Mcp { get; set; }

    /// <summary>The session's GitHub, when a test gives it one (plan revision 114, C13).</summary>
    public IGitHub? GitHub { get; set; }

    /// <summary>The owner's spend limits, asked before every model request (the cost meter of 2026-12-03); none by default.</summary>
    public ISpendGate? Spend { get; set; }

    /// <summary>What the Host adds to a call's arguments, by tool (the web search choices of 2026-12-03); nothing by default.</summary>
    public Func<string, IReadOnlyList<KeyValuePair<string, string>>>? HostAdded { get; set; }

    /// <summary>The session's preview, when a test gives it one: a desktop pane attached (plan revision 167).</summary>
    public IPreview? Preview { get; set; }

    /// <summary>The options each turn runs with, asked before the turn as the Host is (project instructions of 2026-12-10); none by default.</summary>
    public ISessionConfiguration? Configuration { get; set; }

    public KernelPorts Ports => new(WrapWriter(_writer), _reader, WrapBlobs(_writer.Blobs), Tools, ModelOverride ?? Model, Catalog, Time ?? Journal.Clock, Journal.Ids, Egress, Decisions, Random, Tokens, Mcp, GitHub, Spend) { HostAdded = HostAdded, Preview = Preview, Configuration = Configuration, Verdicts = Verdicts, FullRightsFinds = FullRightsFinds };

    /// <summary>A reviewer's <c>verdict</c>, as the Host gives it (2026-12-10); null for a build that offers none.</summary>
    public IToolCatalog? Verdicts { get; set; } = ToolCatalog.CreateVerdict();

    /// <summary>Whether a run with full rights would find a program the sandbox did not (2026-12-11); none by default, as with no way to look.</summary>
    public Func<string, CancellationToken, ValueTask<bool>>? FullRightsFinds { get; set; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A bench whose model gives <paramref name="responses"/> in order.</summary>
    public static async Task<KernelBench> CreateAsync(params IReadOnlyList<ModelEvent>[] responses)
    {
        TempJournal journal = TempJournal.Create();
        return new KernelBench(journal, await journal.OpenWriterAsync(), FakeModelProvider.Answering(responses));
    }

    /// <summary>A bench whose model is the one given.</summary>
    public static async Task<KernelBench> CreateAsync(FakeModelProvider model)
    {
        TempJournal journal = TempJournal.Create();
        return new KernelBench(journal, await journal.OpenWriterAsync(), model);
    }

    /// <summary>The type and payload digest of every event of the journal, in order.</summary>
    public async Task<IReadOnlyList<(string Type, Sha256Digest Payload)>> FingerprintAsync() =>
        [.. (await _reader.ReadAsync(new Seq(1), JournalReader.MaxPageSize, Ct)).Select(static one => (one.Type, one.PayloadSha256))];

    /// <summary>
    /// From here on the bench is another build: it renders tool results in another format and cut shorter, and
    /// words envelopes, stubs, salient lines, markers and the tail differently. The tools it offers and the
    /// configuration it compiles under are the same. For sessions opened afterwards.
    /// </summary>
    public void BecomeALaterBuild()
    {
        Catalog = new MutatedCatalog(Catalog);
        Options = Options with { Renderer = new MutatedRenderer() };
    }

    /// <summary>The boundary value of a session's envelopes.</summary>
    public static string BoundaryOf(SessionId sessionId) => Boundary.For(BoundaryKey, sessionId);

    /// <summary>Whether a call the tool host received is the dry run of a file change.</summary>
    public static bool IsPreview(ToolHostCall call) => call.ArgsCanonical.Span.IndexOf("\"preview\":true"u8) >= 0;

    /// <summary>Replaces the model. A session keeps the model it was started or opened with, so this is for sessions opened afterwards.</summary>
    public void Answer(params IReadOnlyList<ModelEvent>[] responses) => Model = FakeModelProvider.Answering(responses);

    public Task<SessionActor> StartSessionAsync() => StartSessionAsync(WorkspaceId.New(Journal.Ids));

    /// <summary>Starts a session in <paramref name="workspace"/>, which other sessions of the bench may share.</summary>
    public async Task<SessionActor> StartSessionAsync(WorkspaceId workspace)
    {
        SessionActor session = await SessionActor.CreateAsync(Ports, Options, workspace, Presenter, Observer, Ct);
        _sessions.Add(session);
        return session;
    }

    public async Task<SessionActor> OpenSessionAsync(SessionId sessionId)
    {
        SessionActor session = await SessionActor.OpenAsync(Ports, Options, sessionId, Presenter, Observer, Ct);
        _sessions.Add(session);
        return session;
    }

    public async Task SetModeAsync(SessionMode mode) => await PolicyStore.SetModeAsync(_writer, _reader, Journal.Ids, mode, Ct);

    /// <summary>Appends events to a session's stream from outside its actor, as another part of the Host would.</summary>
    public async Task AppendToSessionAsync(SessionId sessionId, params EventPayload[] payloads)
    {
        StreamId stream = StreamId.ForSession(sessionId);
        StreamVersion version = await _reader.GetStreamVersionAsync(stream, Ct);
        NewEvent[] events = [.. payloads.Select(payload => EventRegistry.CreateEvent(EventId.New(Journal.Ids), payload))];
        await _writer.AppendAsync(new AppendBatch(stream, version, events), Ct);
    }

    /// <summary>The decoded events of a session's stream, in order.</summary>
    public async Task<IReadOnlyList<EventPayload>> EventsAsync(SessionId sessionId)
    {
        IReadOnlyList<JournalEvent> stored = await _reader.ReadStreamAsync(StreamId.ForSession(sessionId), StreamVersion.Empty, JournalReader.MaxPageSize, Ct);
        return [.. stored.Select(static one => EventRegistry.Decode(one.Type, one.SchemaVersion, one.Payload.Span))];
    }

    /// <summary>The type names of a session's events, in order.</summary>
    public async Task<IReadOnlyList<string>> TypesAsync(SessionId sessionId) =>
        [.. (await EventsAsync(sessionId)).Select(static payload => EventRegistry.DescriptorOf(payload).Type)];

    /// <summary>How many events of one type a list of type names holds.</summary>
    public static int Count(IReadOnlyList<string> types, string type) => types.Count(candidate => string.Equals(candidate, type, StringComparison.Ordinal));

    /// <summary>
    /// Ends the Host as a crash would. A new writer takes over first and runs recovery, so that nothing the old
    /// Host still tries to write is accepted; then the old actors and the old writer are dropped. A turn that
    /// was running in an old actor ends with the journal's refusal.
    /// </summary>
    public async Task CrashAndRestartAsync()
    {
        JournalWriter dead = _writer;
        _writer = await Journal.OpenWriterBypassingLockAsync();
        foreach (SessionActor session in _sessions)
        {
            await session.DisposeAsync();
        }

        _sessions.Clear();
        await dead.DisposeAsync();
        await _reader.DisposeAsync();
        _reader = Journal.OpenReader();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (SessionActor session in _sessions)
        {
            await session.DisposeAsync();
        }

        await _reader.DisposeAsync();
        await _writer.DisposeAsync();
        Journal.Dispose();
    }
}
