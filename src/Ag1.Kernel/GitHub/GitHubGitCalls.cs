using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.GitHub;

/// <summary>
/// The <c>github</c> tool's push, fetch, pull and clone (GitHub stage 2). Git outside a container never runs and the token never enters
/// one: the Host speaks git's exchange with github.com, and the pinned <c>git.exe</c> in the tool host's container does the rest.
/// A push first reads, contained in T1, what it would send; then asks GitHub which branch is the default; then puts the push, with its
/// branch, whether that is the default, whether forcing was asked, and its commits, to the owner's table and the policy as the call's
/// operation, which hands the bundle to the Host. A fetch, a pull and a clone are the call's T2 operation of the container's
/// <c>gitwire</c>, before whose send the Host fetches into the container's scratch folder; what came from GitHub taints the session.
/// </summary>
internal sealed class GitHubGitCalls(ExecutionScope scope, OperationExecutor? executor = null)
{
    /// <summary>What the journal calls the contained reads before a push or a fetch.</summary>
    public const string OutgoingKind = "github.outgoing", HavesKind = "github.haves";

    /// <summary>Whether <paramref name="prepared"/> is a push, fetch, pull or clone.</summary>
    public static bool IsGit(PreparedToolCall prepared)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        using JsonDocument document = JsonDocument.Parse(prepared.ArgsCanonical);
        return GitHubActions.Find(GitHubRequests.Text(document.RootElement, "action")) is { Git: true };
    }

    /// <summary>Runs a git action's call: its contained reads, then its operation.</summary>
    public async Task RunAsync(ToolCallBlock call, PreparedToolCall prepared, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(prepared);
        OperationExecutor run = executor ?? throw new InvalidOperationException("A git action runs with the executor.");
        using JsonDocument document = JsonDocument.Parse(prepared.ArgsCanonical);
        JsonElement arguments = document.RootElement;
        string action = GitHubRequests.Text(arguments, "action") ?? string.Empty;
        if (scope.Ports.GitHub is not { } gitHub || GitHubCalls.RepositoryOf(gitHub, arguments, action) is not { } repository)
        {
            // The general request says why: no connection, or no repository.
            await run.RunAsync(GitHubCalls.Request(scope, call, prepared), cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!await PinnedAsync(cancellationToken).ConfigureAwait(false))
        {
            await run.RunAsync(Goals.BudgetGate.Refused(prepared, call.Id, new ToolException(ErrorCodes.VerifierUnavailable, $"{action} uses git.exe, which is in no toolchain granted to this session; nothing was run. Ask the user to grant Git's toolchain (ag1s toolchain detect, then ag1s toolchain grant <dir>).")), cancellationToken).ConfigureAwait(false);
            return;
        }

        try
        {
            OperationRequest request = string.Equals(action, "push", StringComparison.Ordinal)
                ? await PushRequestAsync(run, call, prepared, arguments, gitHub, repository, cancellationToken).ConfigureAwait(false)
                : await IncomingRequestAsync(run, call, prepared, arguments, gitHub, repository, action, cancellationToken).ConfigureAwait(false);
            await run.RunAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Ag1Exception refused) when (refused is not JournalException)
        {
            await run.RunAsync(Goals.BudgetGate.Refused(prepared, call.Id, refused as ToolException ?? new ToolException(refused.Code, refused.Message, refused)), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The push itself, in the operation: the bundle and the commits' bytes from the contained read, to the Host.</summary>
    public async Task<GitHubDone> PushAsync(OperationRecord operation, OperationRequest request, JsonElement arguments, string repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(request);
        IGitHub gitHub = scope.Ports.GitHub ?? throw new ToolException(ErrorCodes.GitHubUnavailable, "This session has no GitHub connection; nothing was sent.");
        using JsonDocument host = JsonDocument.Parse(request.HostArguments ?? throw new ToolException(ErrorCodes.GitHubPushRefused, "The push was not read first; nothing was sent."));
        Sha256Digest digest = Sha256Digest.Parse(host.RootElement.GetProperty("outgoing").GetString()!);
        ToolReceipt outgoing = await ReceiptStore.LoadAsync(scope.Ports.Blobs, digest, cancellationToken).ConfigureAwait(false);
        string branch = outgoing.Data.GetProperty("branch").GetString()!;
        string head = outgoing.Data.GetProperty("head").GetString()!;
        byte[] raw = await StreamAsync(outgoing, "commits", cancellationToken).ConfigureAwait(false);
        byte[] bundle = await StreamAsync(outgoing, "pack", cancellationToken).ConfigureAwait(false);
        bool force = arguments.TryGetProperty("force", out JsonElement forced) && forced.ValueKind == JsonValueKind.True;
        var order = new GitHubPushOrder(repository, branch, head, force, [.. Batch(raw).Select(static commit => (commit.Id, (ReadOnlyMemory<byte>)commit.Raw))], bundle);
        GitHubPushed pushed = await gitHub.PushAsync(operation.Id, order, cancellationToken).ConfigureAwait(false);
        string text = pushed.Done && pushed.Commits > 0
            ? pushed.Sentence + "\nIf a pull request is open from this branch, it shows these commits now; do not open another.\n"
            : pushed.Sentence + "\n";
        return new GitHubDone(text, pushed.Done ? 200 : 409, pushed.Done ? null : new ToolException(ErrorCodes.GitHubPushRefused, pushed.Sentence), []);
    }

    /// <summary>The commits in <c>git cat-file --batch</c>'s output: each header line, then its bytes.</summary>
    internal static IEnumerable<(string Id, byte[] Raw)> Batch(byte[] output)
    {
        int at = 0;
        while (at < output.Length)
        {
            int end = Array.IndexOf(output, (byte)'\n', at);
            if (end < 0)
            {
                yield break;
            }

            string[] header = Encoding.ASCII.GetString(output, at, end - at).Split(' ');
            at = end + 1;
            if (header.Length != 3 || !int.TryParse(header[2], NumberStyles.None, CultureInfo.InvariantCulture, out int size) || size < 0 || at + size > output.Length)
            {
                yield break;
            }

            if (string.Equals(header[1], "commit", StringComparison.Ordinal) && GitCommits.IsId(header[0]))
            {
                yield return (header[0], output[at..(at + size)]);
            }

            at += size + 1;
        }
    }

    private async Task<OperationRequest> PushRequestAsync(OperationExecutor run, ToolCallBlock call, PreparedToolCall prepared, JsonElement arguments, IGitHub gitHub, string repository, CancellationToken cancellationToken)
    {
        string branchArgument = GitHubRequests.Text(arguments, "branch") is { } named ? ",\"branch\":\"" + JsonEncodedText.Encode(named) + "\"" : string.Empty;
        OperationRecord outgoing = await run.RunAsync(Internal(OutgoingKind, call.Id + ":outgoing", "{\"op\":\"outgoing\"" + branchArgument + "}", ToolEffect.Read, ContainmentTier.ReadOnly), cancellationToken).ConfigureAwait(false);
        ToolReceipt receipt = await ReadAsync(outgoing, "The folder's branch could not be read", cancellationToken).ConfigureAwait(false);
        string branch = receipt.Data.GetProperty("branch").GetString()!;
        string? defaultBranch = await gitHub.DefaultBranchAsync(repository, cancellationToken).ConfigureAwait(false)
            ?? throw new ToolException(ErrorCodes.GitHubGitFailed, $"GitHub did not say which branch of {repository} is its default, so nothing was pushed. Try again.");
        bool isDefault = string.Equals(branch, defaultBranch, StringComparison.Ordinal);
        bool force = arguments.TryGetProperty("force", out JsonElement forced) && forced.ValueKind == JsonValueKind.True;
        List<GitCommit> commits = [.. Batch(await StreamAsync(receipt, "commits", cancellationToken).ConfigureAwait(false)).Select(static commit => GitCommits.Read(commit.Id, commit.Raw)).OfType<GitCommit>()];
        int files = receipt.Data.GetProperty("files").GetInt32();
        string[] changed = [.. receipt.Data.GetProperty("changed").EnumerateArray().Select(static file => file.GetString() ?? string.Empty)];
        IReadOnlyList<ApprovalField> extra =
        [
            new("Branch", branch + (isDefault ? " (the default branch)" : string.Empty)),
            new("Commits", Commits(commits)),
            new("Files changed", files == 0 ? "None" : string.Create(CultureInfo.InvariantCulture, $"{files}: ") + string.Join(", ", changed.Take(20)) + (files > 20 ? ", …" : string.Empty)),
        ];
        return GitHubCalls.Request(scope, call, prepared, new GitHubPush(branch, isDefault, force), extra) with
        {
            HostArguments = Encoding.UTF8.GetBytes("{\"outgoing\":\"" + outgoing.ResultDigest + "\"}"),
        };
    }

    private async Task<OperationRequest> IncomingRequestAsync(OperationExecutor run, ToolCallBlock call, PreparedToolCall prepared, JsonElement arguments, IGitHub gitHub, string repository, string action, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> haves = [];
        if (!string.Equals(action, "clone", StringComparison.Ordinal))
        {
            OperationRecord state = await run.RunAsync(Internal(HavesKind, call.Id + ":haves", "{\"op\":\"haves\"}", ToolEffect.Read, ContainmentTier.ReadOnly), cancellationToken).ConfigureAwait(false);
            ToolReceipt receipt = await ReadAsync(state, "This folder is not a git repository: clone into it first", cancellationToken).ConfigureAwait(false);
            haves = [.. receipt.Data.GetProperty("haves").EnumerateArray().Select(static have => have.GetString() ?? string.Empty)];
        }

        OperationRequest decided = GitHubCalls.Request(scope, call, prepared);
        if (decided.Refusal is not null)
        {
            return decided;
        }

        string name = "ag1-fetch-" + Sha256Digest.Compute(Encoding.UTF8.GetBytes(Domain.Ids.ArtifactId.New(scope.Ports.Ids).ToString())).ToString()["sha256:".Length..][..32];
        var order = new GitHubFetchOrder(repository, GitHubRequests.Text(arguments, "branch"), haves, name);
        Domain.Ids.OperationId operation = default;
        string hostArguments = "{\"op\":\"incoming\",\"mode\":\"" + action + "\",\"name\":\"" + name + "\",\"repository\":\"" + JsonEncodedText.Encode(repository) + "\"}";
        return decided with
        {
            ToolHostTool = KernelTools.GitWire,
            Effect = ToolEffect.WriteWorkspace,
            Tier = ContainmentTier.Write,
            MutatesWorkspace = !string.Equals(action, "fetch", StringComparison.Ordinal),
            DurableState = DurableState.Workspace,
            HostArguments = Encoding.UTF8.GetBytes(hostArguments),
            AfterProposed = proposed =>
            {
                operation = proposed.Id;
                return Task.CompletedTask;
            },

            // The Host fetches into the container's scratch folder before the container takes it in.
            BeforeSend = async stop => await gitHub.FetchAsync(operation, order, stop).ConfigureAwait(false),
            Settles = (settled, receipt, _) =>
            {
                if (string.Equals(action, "clone", StringComparison.Ordinal) && receipt.Error is null)
                {
                    gitHub.Link(repository);
                }

                return Task.FromResult<IReadOnlyList<EventPayload>>([new SessionTainted(GitHubCalls.Source, settled.Id)]);
            },
        };
    }

    private async Task<bool> PinnedAsync(CancellationToken cancellationToken)
    {
        if (scope.CurrentEnvironment.Interpreters.Any(static program => string.Equals(program.Shell, KernelTools.GitPinned, StringComparison.Ordinal)))
        {
            return true;
        }

        scope.AddPrograms(await scope.Ports.ToolHost.PinProgramsAsync(scope.Record.SessionId, scope.Record.WorkspaceId, [KernelTools.GitProgram], cancellationToken).ConfigureAwait(false));
        return scope.CurrentEnvironment.Interpreters.Any(static program => string.Equals(program.Shell, KernelTools.GitPinned, StringComparison.Ordinal));
    }

    private async Task<ToolReceipt> ReadAsync(OperationRecord ran, string failed, CancellationToken cancellationToken)
    {
        if (ran.ResultDigest is not { } digest)
        {
            throw new ToolException(ErrorCodes.GitHubGitFailed, failed + "; nothing was sent.");
        }

        ToolReceipt receipt = await ReceiptStore.LoadAsync(scope.Ports.Blobs, digest, cancellationToken).ConfigureAwait(false);
        return ran.State == OperationState.Succeeded && receipt.Error is null
            ? receipt
            : throw new ToolException(ErrorCodes.GitHubGitFailed, (receipt.Error?.Message is { Length: > 0 } why ? why : failed + ".") + " Nothing was sent.");
    }

    private async Task<byte[]> StreamAsync(ToolReceipt receipt, string name, CancellationToken cancellationToken) =>
        receipt.Streams.FirstOrDefault(stream => string.Equals(stream.Name, name, StringComparison.Ordinal)) is { } found
            ? await ReceiptStore.ReadAsync(scope.Ports.Blobs, found.Sha256, cancellationToken).ConfigureAwait(false)
            : [];

    private static string Commits(List<GitCommit> commits)
    {
        if (commits.Count == 0)
        {
            return "None new: the branch points at commits GitHub has";
        }

        IEnumerable<string> lines = commits.Take(20).Select(static commit => commit.Id[..7] + " " + commit.Subject);
        return string.Create(CultureInfo.InvariantCulture, $"{commits.Count}{(commits.Count >= GitCommits.MaxRead ? " or more" : string.Empty)}:\n") + string.Join('\n', lines) + (commits.Count > 20 ? "\n…" : string.Empty);
    }

    private static OperationRequest Internal(string kind, string callId, string arguments, ToolEffect effect, ContainmentTier tier) => new(
        kind,
        KernelTools.GitWireEntry,
        callId,
        Encoding.UTF8.GetBytes(arguments),
        effect,
        tier,
        MutatesWorkspace: false,
        KernelTools.GitWireEntry.TimeoutMsDefault,
        new Dictionary<string, string>(StringComparer.Ordinal),
        Target: null,
        Describe: static () => [])
    {
        DurableState = DurableState.None,
    };
}
