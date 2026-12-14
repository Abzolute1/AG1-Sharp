using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;
using Ag1.Journal;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Probe.Support;

/// <summary>
/// The rig of the egress probes (design spec P2.6, revision 8): a real Host, Kernel, launcher and tier, the tool
/// host that only the tests publish, the probes' own catalog, and the two seams of §7.6, "Test seam": a resolver
/// that answers what the probe says and a connector that leads every checked address to a loopback server. An
/// owner attends every session and answers its questions as the probe says, yes unless told otherwise.
/// </summary>
internal sealed class EgressProbeBench : IAsyncDisposable
{
    /// <summary>The tool host with the probe-only tool, in the folder containers may read.</summary>
    public const string ToolHost = "ag1s-egressprobe.exe";

    private int _workspaces;
    private HostBench? _host;

    private EgressProbeBench() => Connector = new LoopbackConnector(Server);

    /// <summary>Where every connection the Host makes ends: the Host's only listener a fetch could reach.</summary>
    public LoopbackHttpServer Server { get; } = new();

    public ScriptedResolver Resolver { get; } = new();

    public LoopbackConnector Connector { get; }

    public HostBench Host => _host ?? throw new InvalidOperationException("The Host has not started.");

    /// <summary>The questions the owner was asked, in order.</summary>
    public List<ApprovalRequestedBody> Asked { get; } = [];

    /// <summary>How the owner answers a question; yes unless a probe says otherwise.</summary>
    public Func<ApprovalRequestedBody, ApprovalDecision> Decide { get; set; } = static _ => ApprovalDecision.Approve;

    public static async Task<EgressProbeBench> StartAsync(EgressProbeCatalog? catalog = null)
    {
        var bench = new EgressProbeBench();
        try
        {
            await bench.StartHostAsync(catalog ?? new EgressProbeCatalog());
        }
        catch
        {
            // A bench whose Host did not start is taken down again here.
            await bench.DisposeAsync();
            throw;
        }

        return bench;
    }

    /// <summary>The arguments of a fetch of <paramref name="url"/>.</summary>
    public static string Fetch(string url) => $$"""{"url":"{{url}}"}""";

    /// <summary>
    /// One turn of a new session in a new workspace: the model calls <c>egress_probe</c> once for each URL, in
    /// order, then ends. Returns the session.
    /// </summary>
    public async Task<SessionId> RunAsync(params string[] urls)
    {
        TestClient owner = await OwnerAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(Host.NewDirectory($"workspace-{Interlocked.Increment(ref _workspaces)}"));
        return await RunAsync(owner, workspace.WorkspaceId, urls);
    }

    /// <summary>One turn of a new session of <paramref name="owner"/> in <paramref name="workspace"/>.</summary>
    public static async Task<SessionId> RunAsync(TestClient owner, WorkspaceId workspace, params string[] urls)
    {
        IReadOnlyList<ModelEvent>[] calls = [.. urls.Select(static (url, index) => ModelScript.Call(($"c{index + 1}", EgressProbeCatalog.Tool, Fetch(url))))];
        SessionInfoBody session = await owner.CreateSessionAsync(workspace, HostBench.Script([.. calls, ModelScript.Say("Done.")]));
        await PromptAsync(owner, session.SessionId);
        return session.SessionId;
    }

    /// <summary>Sends the prompt of a session whose script was written and waits for its turn to end.</summary>
    public static async Task<TurnResultBody> PromptAsync(TestClient owner, SessionId session) => await owner.PromptAsync(session, "Fetch them.");

    /// <summary>An owner who records each question and answers it as <see cref="Decide"/> says.</summary>
    public async Task<TestClient> OwnerAsync()
    {
        TestClient owner = await Host.ConnectAsync();
        owner.OnApproval = shown =>
        {
            lock (Asked)
            {
                Asked.Add(shown);
            }

            return new ApprovalAnswerBody(shown.ApprovalId, shown.ActionDigest, Decide(shown), shown.DisplayDigests());
        };

        return owner;
    }

    /// <summary>The events of the journal that are of type <typeparamref name="T"/>, in order.</summary>
    public async Task<IReadOnlyList<T>> EventsAsync<T>()
        where T : EventPayload =>
        [.. (await Host.EventsAsync()).OfType<T>()];

    /// <summary>The receipt of the operation that settled with <paramref name="operation"/>, read from the blob store.</summary>
    public async Task<ToolReceipt> ReceiptAsync(OperationId operation)
    {
        IReadOnlyList<EventPayload> events = await Host.EventsAsync();
        Domain.Primitives.Sha256Digest digest = events.OfType<OpSucceeded>().Where(settled => settled.OperationId == operation).Select(static settled => settled.ResultDigest)
            .Concat(events.OfType<OpFailed>().Where(settled => settled.OperationId == operation).Select(static settled => settled.ResultDigest))
            .Single();
        return await Host.ReceiptAsync(digest);
    }

    /// <summary>The bytes of a blob of the journal.</summary>
    public async Task<byte[]> BlobAsync(Domain.Primitives.Sha256Digest digest) =>
        await File.ReadAllBytesAsync(new JournalPaths(Host.Options.JournalDirectory).BlobFile(digest), TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_host is { } host)
            {
                await host.DisposeAsync();
            }
        }
        finally
        {
            await Server.DisposeAsync();
        }
    }

    private async Task StartHostAsync(EgressProbeCatalog catalog) =>
        _host = await HostBench.StartAsync(composition: new HostComposition(catalog, Path.Combine(ProbeToolchain.Directory, ToolHost), Resolver, Connector));
}
