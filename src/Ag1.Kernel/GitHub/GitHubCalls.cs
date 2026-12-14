using System.Buffers;
using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Canonical;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.GitHub;

/// <summary>
/// The <c>github</c> tool, run by the Kernel over the session's GitHub port (P7.4 contract 8; plan revision 114, design notes
/// C13). Each call is journal-first and sent once by the Host with the token. Whether it runs, asks or is refused is the owner's GitHub
/// table's, through the session's one decision point (<see cref="IGitHub.Decide"/>, 2026-12-03). What GitHub answers is enveloped as
/// <c>web:github</c>, taints the session, and is kept as the operation's output.
/// </summary>
internal sealed class GitHubCalls(ExecutionScope scope)
{
    /// <summary>The source a result is enveloped under, and the session's taint.</summary>
    public const string Source = "web:github";

    /// <summary>The origin every request of the API reaches.</summary>
    public const string Origin = "https://api.github.com";

    /// <summary>The origin git's own exchange reaches (stage 2).</summary>
    public const string GitOrigin = "https://github.com";

    /// <summary>The operation of a call, as the policy is to see it: a network read, or a write F-9 asks about.</summary>
    public static OperationRequest Request(ExecutionScope scope, ToolCallBlock call, PreparedToolCall prepared) => Request(scope, call, prepared, push: null, extra: []);

    /// <summary>
    /// The operation of a call, with a push's facts (stage 2) as the Kernel found them before asking: the branch, whether GitHub names it the
    /// default branch, whether forcing was asked; and the fields the approval shows besides the call's own, such as the commits pushed.
    /// </summary>
    public static OperationRequest Request(ExecutionScope scope, ToolCallBlock call, PreparedToolCall prepared, GitHubPush? push, IReadOnlyList<ApprovalField> extra)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(prepared);
        using JsonDocument document = JsonDocument.Parse(prepared.ArgsCanonical);
        JsonElement arguments = document.RootElement;
        string action = Text(arguments, "action") ?? string.Empty;
        GitHubActions.Action? known = GitHubActions.Find(action);
        bool write = known is { Class: not GitHubActionClass.Read };
        string origin = known is { Git: true } ? GitOrigin : Origin;
        var request = new OperationRequest(
            prepared.Entry.Name,
            prepared.Entry,
            call.Id,
            prepared.ArgsCanonical,
            ToolEffect.Network,
            ContainmentTier.ReadOnly,
            MutatesWorkspace: false,
            prepared.TimeoutMs,
            prepared.RuleArguments,
            Target: null,
            () => [.. scope.Ports.Catalog.Describe(prepared, scope.Environment, preview: null), .. extra, .. ToolCallRunner.Destinations([origin])],
            Origins: [origin],
            CommandDigest: CommandDigest(prepared.ArgsCanonical.Span))
        {
            Egress = true,
            ExternalWrite = write,
        };
        if (scope.Ports.GitHub is not { } gitHub)
        {
            return request with { Refusal = new ToolException(ErrorCodes.GitHubUnavailable, "This session has no GitHub connection; nothing was sent. The owner connects GitHub in Settings; sessions started after that can use github.") };
        }

        if (known is null || RepositoryOf(gitHub, arguments, action) is not { } repository)
        {
            string why = known is null ? $"'{action}' is not an action of github." : string.Equals(action, "clone", StringComparison.Ordinal) ? "clone needs owner and repo." : "This folder has no GitHub repository of its own: give owner and repo.";
            return request with { Effect = ToolEffect.Read, Egress = false, ExternalWrite = false, Refusal = new ToolException(ErrorCodes.ToolArgumentsInvalid, why + " Nothing was sent.") };
        }

        // The owner's GitHub table decides before anything is asked or sent (2026-12-03): a refused call reaches nothing, so it is put to
        // the policy as the read of nothing it is, and the user is not asked about what will not happen; its refusal is the model's answer.
        // A call that runs or asks carries the table's facts, from which the policy decides under the access level as it is then.
        GitHubVerdict verdict = gitHub.Decide(new GitHubQuestion(repository, known.Class, scope.Mode, scope.Record.Tainted, push, GitHubRequests.WhatOf(action, arguments)));
        if (verdict.Outcome == GitHubOutcome.Refuse || verdict.Facts is null)
        {
            return request with { Effect = ToolEffect.Read, Egress = false, ExternalWrite = false, Refusal = new ToolException(ErrorCodes.GitHubAccessDenied, verdict.Sentence) };
        }

        // A repository the call does not name is the folder's: the approval says which.
        Func<IReadOnlyList<ApprovalField>> describe = Text(arguments, "owner") is null
            ? () => [new ApprovalField("Repository", repository), .. request.Describe()]
            : request.Describe;
        return verdict.Outcome == GitHubOutcome.Ask
            ? request with { GitHub = verdict.Facts, Describe = () => [new ApprovalField("Why", verdict.Sentence), .. describe()] }
            : request with { GitHub = verdict.Facts, Describe = describe };
    }

    /// <summary>The repository a call works on: the one it names, else the chat folder's own; null when there is neither, or for a clone that names none.</summary>
    public static string? RepositoryOf(IGitHub gitHub, JsonElement arguments, string action)
    {
        ArgumentNullException.ThrowIfNull(gitHub);
        if (Text(arguments, "owner") is { } owner && Text(arguments, "repo") is { } repo)
        {
            return owner + "/" + repo;
        }

        return string.Equals(action, "clone", StringComparison.Ordinal) ? null : gitHub.Folder.Own;
    }

    /// <summary>The class of an action of the tool (<see cref="GitHubActions"/>).</summary>
    public static GitHubActionClass ClassOf(string action) => GitHubActions.ClassOf(action);

    /// <summary>The digest a call's approval binds: the API's origin and the canonical arguments.</summary>
    public static Sha256Digest CommandDigest(ReadOnlySpan<byte> argumentsCanonical)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("arguments", Sha256Digest.Compute(argumentsCanonical).ToString());
            writer.WriteString("origin", Origin);
            writer.WriteString("tool", KernelTools.GitHub);
            writer.WriteEndObject();
        }

        return Sha256Digest.Compute(CanonicalJson.Canonicalize(buffer.WrittenSpan));
    }

    /// <summary>The source a <c>github</c> result is enveloped under, from its receipt; null for any other tool.</summary>
    public static string? EnvelopeSource(string tool, ToolReceipt receipt) =>
        string.Equals(tool, KernelTools.GitHub, StringComparison.Ordinal) && receipt.Data.ValueKind == JsonValueKind.Object
        && receipt.Data.TryGetProperty("source", out JsonElement source) && string.Equals(source.GetString(), Source, StringComparison.Ordinal)
            ? Source
            : null;

    /// <summary>
    /// A call: its requests sent, each once; then the taint before the outcome and GitHub's answers after it, in one batch. A status that
    /// is not a success is the call's failure, with what GitHub said.
    /// </summary>
    public async Task<KernelPlan> SendAsync(OperationRecord operation, OperationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(request);
        IGitHub gitHub = scope.Ports.GitHub ?? throw new ToolException(ErrorCodes.GitHubUnavailable, "This session has no GitHub token; nothing was sent.");
        using JsonDocument document = JsonDocument.Parse(request.ArgsCanonical);
        JsonElement arguments = document.RootElement;
        string action = Text(arguments, "action") ?? string.Empty;
        string repository = RepositoryOf(gitHub, arguments, action) ?? throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "This folder has no GitHub repository of its own: give owner and repo. Nothing was sent.");
        var reads = new GitHubReads(gitHub, operation.Id);
        string number = GitHubRequests.Number(arguments, "number");

        // A failure of a send is settled by the run: a write whose request may have left is of unknown effect (audit 2026-12-02 K1).
        GitHubDone done = action switch
        {
            "pr_view" => await reads.PullAsync(repository, number, cancellationToken).ConfigureAwait(false),
            "checks_view" => await reads.ChecksAsync(repository, arguments, wait: false, cancellationToken).ConfigureAwait(false),
            "checks_wait" => await reads.ChecksAsync(repository, arguments, wait: true, cancellationToken).ConfigureAwait(false),
            "run_view" => await reads.RunAsync(repository, GitHubRequests.Number(arguments, "run_id"), cancellationToken).ConfigureAwait(false),
            "job_log" => await reads.LogAsync(repository, GitHubRequests.Number(arguments, "job_id"), cancellationToken).ConfigureAwait(false),
            "pr_ready" => await reads.ReadyAsync(repository, number, cancellationToken).ConfigureAwait(false),
            "issue_edit" => await reads.IssueEditAsync(repository, arguments, cancellationToken).ConfigureAwait(false),
            "push" => await new GitHubGitCalls(scope).PushAsync(operation, request, arguments, repository, cancellationToken).ConfigureAwait(false),
            _ => await reads.SingleAsync(action, GitHubRequests.Build(action, arguments, repository), cancellationToken).ConfigureAwait(false),
        };
        return await PlanAsync(operation, done).ConfigureAwait(false);
    }

    /// <summary>
    /// The checks of one commit: its statuses, its check runs, and when GitHub refuses the check runs the workflow runs of the commit; each
    /// read once, and what could not be read said in the answer. The call fails only when nothing could be read.
    /// </summary>
    public static async Task<GitHubDone> ChecksAsync(IGitHub gitHub, OperationId operation, GitHubRequest checkRuns, string commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gitHub);
        ArgumentNullException.ThrowIfNull(checkRuns);
        string path = checkRuns.PathAndQuery.Split('?', 2)[0][..^"/check-runs".Length];
        (GitHubResponse? statuses, string? statusesUnread) = await TryAsync(gitHub, operation, Get(path + "/status"), cancellationToken).ConfigureAwait(false);
        GitHubResponse checks = await gitHub.SendAsync(operation, checkRuns, cancellationToken).ConfigureAwait(false);
        GitHubResponse? runs = null;
        string? runsUnread = null;
        if (checks.Status == 403)
        {
            string repository = path[..path.IndexOf("/commits/", StringComparison.Ordinal)];
            string filter = commit.Length == 40 && commit.All(char.IsAsciiHexDigit) ? "head_sha=" : "branch=";
            (runs, runsUnread) = await TryAsync(gitHub, operation, Get(repository + "/actions/runs?" + filter + Uri.EscapeDataString(commit) + "&per_page=30"), cancellationToken).ConfigureAwait(false);
        }

        var parts = new List<GitHubPart>
        {
            new("statuses", statuses, statusesUnread ?? Unread(statuses)),
            new("checks", checks, Unread(checks)),
        };
        if (checks.Status == 403)
        {
            parts.Add(new("runs", runs, runsUnread ?? Unread(runs)));
        }

        var answers = new List<(GitHubResponse, string)>();
        foreach ((GitHubResponse? answer, string selector) in new[] { (statuses, "github.statuses"), (checks, "github.response"), (runs, "github.runs") })
        {
            if (answer is not null)
            {
                answers.Add((answer, selector));
            }
        }

        string text = GitHubText.Checks(parts);
        bool anyRead = parts.Exists(static part => part.Answer is { Succeeded: true });
        return new GitHubDone(text, checks.Status, anyRead ? null : new ToolException(ErrorCodes.GitHubStatus, text), answers);
    }

    /// <summary>One read whose failure to be sent is said rather than thrown.</summary>
    private static async Task<(GitHubResponse? Answer, string? Unread)> TryAsync(IGitHub gitHub, OperationId operation, GitHubRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return (await gitHub.SendAsync(operation, request, cancellationToken).ConfigureAwait(false), null);
        }
        catch (Ag1Exception unsent)
        {
            return (null, unsent.Message);
        }
    }

    /// <summary>Why an answer could not be read; null for one that could.</summary>
    internal static string? Unread(GitHubResponse? response) => response is null || response.Succeeded ? null : Said(response);

    /// <summary>The plan of a call that came to <paramref name="done"/>: the taint first, then the outcome, then GitHub's answers kept.</summary>
    public async Task<KernelPlan> PlanAsync(OperationRecord operation, GitHubDone done)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(done);
        var stored = new List<(BlobReference Stored, string Selector)>();
        foreach ((GitHubResponse answer, string selector) in done.Answers)
        {
            stored.Add((await ReceiptStore.StoreAsync(scope.Ports.Blobs, answer.Body).ConfigureAwait(false), selector));
        }

        JsonElement result = Data(writer =>
        {
            writer.WriteString("source", Source);
            writer.WriteString("text", done.Text);
            writer.WriteNumber("status", done.Status);
        });
        return new KernelPlan([new SessionTainted(Source, operation.Id)], result)
        {
            Failure = done.Failure,

            // The responses are outputs of the settled operation, so they are recorded after the outcome, in its batch.
            AfterOutcome = [.. stored.Select(kept => new ArtifactRecorded(ArtifactId.New(scope.Ports.Ids), ArtifactKind.Output, kept.Stored.Digest, kept.Stored.Size, KernelTools.GitHub, operation.Id, Selector: kept.Selector))],
        };
    }

    /// <summary>The model's text of an answer, and the call's failure when the answer is not a success or cannot be read.</summary>
    internal static (string Text, ToolException? Failure) Answer(string action, GitHubResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (!response.Succeeded)
        {
            string text = Said(response);
            return (text, new ToolException(ErrorCodes.GitHubStatus, text));
        }

        try
        {
            return (GitHubText.Of(action, response), null);
        }
        catch (Exception unreadable) when (unreadable is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            string text = response.Truncated
                ? $"GitHub's answer was longer than {GitHubResponse.MaxBytes / (1024 * 1024)} MiB and was cut, so it could not be read."
                : "GitHub's answer is not the JSON this action returns.";
            return (text, new ToolException(ErrorCodes.GitHubMalformed, text));
        }
    }

    /// <summary>What a failed answer says: the Host's plain words when it has them, else GitHub's status and message.</summary>
    internal static string Said(GitHubResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (response.Problem is { Length: > 0 } problem)
        {
            return problem;
        }

        string said = GitHubText.Message(response.Body.Span) is { } message ? ": " + message : ".";
        return string.Create(CultureInfo.InvariantCulture, $"GitHub answered {response.Status}{said}");
    }

    private static GitHubRequest Get(string path) => new("GET", path, GitHubRequest.Json);

    private static JsonElement Data(Action<Utf8JsonWriter> members)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            members(writer);
            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }

    private static string? Text(JsonElement arguments, string name) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
