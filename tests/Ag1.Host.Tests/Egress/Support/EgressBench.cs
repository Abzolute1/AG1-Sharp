using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Host.Egress;
using Ag1.Journal;
using Ag1.Kernel.Sessions;
using Ag1.Testing.Journals;

namespace Ag1.Host.Tests.Egress.Support;

/// <summary>
/// The Host's egress service with its two seams in a test: a scripted resolver and a connector to a loopback
/// server. A real journal holds the policy and a real blob store keeps what is stored; the ledger records in
/// order. A request is sent as a tool host in the network tier would send it, and every envelope of the answer
/// is kept.
/// </summary>
internal sealed class EgressBench : IAsyncDisposable
{
    public const string Origin = "https://example.com";

    /// <summary>A public address no packet is ever sent to: the connector leads it to the loopback server.</summary>
    public const string Public = "93.184.215.14";

    private readonly TempJournal _journal;
    private readonly JournalWriter _writer;
    private readonly JournalReader _reader;
    private readonly object _connection = new();

    private EgressBench(TempJournal journal, JournalWriter writer)
    {
        _journal = journal;
        _writer = writer;
        _reader = journal.OpenReader();
        Connector = new LoopbackConnector(Server);
        Service = new EgressService(Resolver, Connector, writer.Blobs, _reader);
    }

    public LoopbackHttpServer Server { get; } = new();

    public ScriptedResolver Resolver { get; } = new();

    public LoopbackConnector Connector { get; }

    public EgressService Service { get; }

    public RecordingLedger Ledger { get; } = new();

    public SessionId Session { get; } = new(0x5e55);

    public OperationId Operation { get; } = new(0x0be7);

    public IBlobStore Blobs => _writer.Blobs;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<EgressBench> CreateAsync()
    {
        TempJournal journal = TempJournal.Create();
        return new EgressBench(journal, await journal.OpenWriterAsync());
    }

    /// <summary>The body of an <c>egress.fetch</c>.</summary>
    public EgressFetchBody Fetch(string url, string method = "GET", string? body = null, int maxResponseBytes = 1 << 20, params (string Name, string Value)[] headers) =>
        new(Operation, method, url, [.. headers.Select(static header => new EgressHeaderBody(header.Name, header.Value))], maxResponseBytes, body);

    /// <summary>The egress list of the turn the operation runs in, as the Kernel hands it over with the grant; empty unless a test admits a turn.</summary>
    public IReadOnlyList<EgressAllowEntry> TurnEgress { get; set; } = [];

    /// <summary>Opens the gate for the bench's operation.</summary>
    public IAsyncDisposable Open(bool approved = true, params string[] origins) =>
        Service.Open(new EgressGrant(Session, Operation, origins.Length == 0 ? [Origin] : origins, approved, TurnEgress), Ledger);

    /// <summary>Takes the turn's egress list from the policy as it is now, as the Kernel does when it admits a turn.</summary>
    public async Task AdmitTurnAsync() => TurnEgress = (await PolicyStore.ReadAsync(_reader, Ct)).Egress;

    /// <summary>Sends one request as a tool host of <paramref name="tier"/> in the bench's session, and returns every envelope of the answer.</summary>
    public async Task<IReadOnlyList<Envelope>> SendAsync(EgressFetchBody fetch, ulong requestId = 1, ContainmentTier tier = ContainmentTier.WriteNet, SessionId? session = null)
    {
        var sent = new List<Envelope>();
        var caller = new EgressCaller(session ?? Session, tier, _connection);
        await Service.FetchAsync(caller, requestId, IpcBody.Encode(fetch), envelope =>
        {
            lock (sent)
            {
                sent.Add(envelope);
            }

            return ValueTask.CompletedTask;
        });
        return sent;
    }

    /// <summary>Sends a body that is not one of the shapes of <c>egress.fetch</c>.</summary>
    public async Task<IReadOnlyList<Envelope>> SendRawAsync(JsonElement body)
    {
        var sent = new List<Envelope>();
        await Service.FetchAsync(new EgressCaller(Session, ContainmentTier.WriteNet, _connection), 1, body, envelope =>
        {
            sent.Add(envelope);
            return ValueTask.CompletedTask;
        });
        return sent;
    }

    /// <summary>Stops the request <paramref name="requestId"/> of the bench's connection.</summary>
    public void Cancel(ulong requestId) =>
        Service.Cancel(new EgressCaller(Session, ContainmentTier.WriteNet, _connection), IpcBody.Encode(new EgressCancelBody(requestId)));

    /// <summary>Puts an origin on the policy's egress list.</summary>
    public async Task AllowAsync(string host) =>
        await PolicyStore.AddEgressAsync(_writer, _reader, _journal.Ids, EgressAllowEntry.Create(host), Ct);

    /// <summary>Takes an origin off the policy's egress list.</summary>
    public async Task DisallowAsync(string host) =>
        await PolicyStore.RemoveEgressAsync(_writer, _reader, _journal.Ids, EgressAllowEntry.Create(host), Ct);

    /// <summary>The bytes a blob holds.</summary>
    public async Task<byte[]> BlobAsync(Sha256Digest digest)
    {
        await using Stream stream = await _writer.Blobs.OpenReadAsync(digest, Ct);
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, Ct);
        return copy.ToArray();
    }

    /// <summary>The code of an error envelope.</summary>
    public static string Code(Envelope envelope)
    {
        Assert.Equal(EnvelopeKind.Error, envelope.Kind);
        return IpcBody.Decode<ErrorBody>(envelope.Body).Code;
    }

    /// <summary>The body the chunk events of an answer carry, joined.</summary>
    public static byte[] Body(IReadOnlyList<Envelope> answer) =>
        [.. answer.Where(static envelope => envelope.Kind == EnvelopeKind.Event).SelectMany(static envelope => EgressMessages.Decode(IpcBody.Decode<EgressChunkBody>(envelope.Body).Data)!)];

    public async ValueTask DisposeAsync()
    {
        await Server.DisposeAsync();
        await _reader.DisposeAsync();
        await _writer.DisposeAsync();
        _journal.Dispose();
    }
}
