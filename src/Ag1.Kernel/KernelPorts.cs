using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ports;

namespace Ag1.Kernel;

/// <summary>
/// Everything the kernel reaches outside itself, as ports (design spec §5.4). The Host supplies the real
/// adapters; a test supplies deterministic ones.
/// </summary>
/// <param name="Journal">The single journal writer.</param>
/// <param name="Reader">A reader of the same journal.</param>
/// <param name="Blobs">The blob store prompts, responses, receipts and tool output are kept in.</param>
/// <param name="ToolHost">The way to the tool hosts.</param>
/// <param name="Model">The model.</param>
/// <param name="Catalog">The tools of this build.</param>
/// <param name="Time">The clock.</param>
/// <param name="Ids">The source of identifiers.</param>
/// <param name="Egress">
/// The Host's egress for tier T3 (design spec §7.6). Without one no operation's gate is opened, and the Host
/// refuses every request a tool host makes.
/// </param>
/// <param name="Decisions">
/// The owner's decisions a goal's start asks for: the activation of <c>.ag1s/verify.json</c> verifiers (plan revision 45,
/// R12). Without it no such verifier is activated, as with no owner attending.
/// </param>
/// <param name="Random">
/// The source of the retry policy's jitter (P5.4 contract 9; plan revision 64, design notes
/// C3). Without one the operating system's generator is used.
/// </param>
/// <param name="Tokens">
/// The exact counter of a local server's tokenizer, which seeds a session's calibration (P5.4 contract 10; plan revision 65,
/// design notes C4). Without one no session is seeded.
/// </param>
/// <param name="Mcp">
/// The registered MCP servers, as this session reaches them (P7.4 contract 5; plan revision 112, design notes
/// C11). Without them <c>mcp_search</c> and <c>mcp_call</c> are refused.
/// </param>
/// <param name="GitHub">
/// GitHub's REST API with the vault's token (P7.4 contract 8; plan revision 114, design notes C13). Without it the
/// session is not offered <c>github</c> (AC-7.10).
/// </param>
/// <param name="Spend">
/// The owner's spend limits, asked before every model request (the cost meter of 2026-12-03). Without them no request is held back.
/// </param>
public sealed record KernelPorts(
    IJournalWriter Journal,
    IJournalReader Reader,
    IBlobStore Blobs,
    IToolHostClient ToolHost,
    IModelProvider<ModelRequest, ModelEvent> Model,
    IToolCatalog Catalog,
    TimeProvider Time,
    IIdSource Ids,
    IEgressGate? Egress = null,
    IOwnerDecisions? Decisions = null,
    IRandomSource? Random = null,
    ITokenCounter? Tokens = null,
    IMcpServers? Mcp = null,
    IGitHub? GitHub = null,
    ISpendGate? Spend = null)
{
    /// <summary>
    /// The stops of the children that run now (plan revision 89, C34): one registry for a session and every child it runs, since
    /// a child's ports are its parent's with another catalog.
    /// </summary>
    public Subagents.ChildStops Children { get; init; } = new();

    /// <summary>
    /// Where a session's options come from before each turn (audit 2026-12-02, P1 and P9): the model chosen for it, switchable
    /// while the Host runs. Without it a session keeps the options it was opened with.
    /// </summary>
    public ISessionConfiguration? Configuration { get; init; }

    /// <summary>
    /// What the Host adds to a call's arguments before the tool host is sent them, by tool name (2026-12-03): the user's web search
    /// choices, the search and the region, for <c>web_search</c>. The model never sets them (its schema has no such members), the
    /// policy and the approval see the model's arguments, and the operation records what was sent. Without it nothing is added.
    /// </summary>
    public Func<string, IReadOnlyList<KeyValuePair<string, string>>>? HostAdded { get; init; }

    /// <summary>
    /// The session's page in the desktop's preview pane (design spec P9.0, plan revision 167). Without it the session is not offered
    /// <c>preview</c>: the Host gives it only to a session loaded while a desktop app shows previews.
    /// </summary>
    public IPreview? Preview { get; init; }

    /// <summary>
    /// The reviewer's own tool, <c>verdict</c>, in a catalog of its own (2026-12-10): a reviewer is offered it beside its session's reading
    /// tools, and no session's catalog holds it. Without it no review runs.
    /// </summary>
    public IToolCatalog? Verdicts { get; init; }

    /// <summary>
    /// Whether a program a contained <c>shell</c> command could not find is found where a run with the user's full rights looks
    /// (2026-12-11): the Host looks in the folders that run gets, which the sandbox cannot see. Without it no command blocked for a
    /// missing program is offered again, since nothing says the second run would find it.
    /// </summary>
    public Func<string, CancellationToken, ValueTask<bool>>? FullRightsFinds { get; init; }
}
