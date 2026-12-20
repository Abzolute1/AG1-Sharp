using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Canonical;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Execution;

/// <summary>
/// Turns one tool call of the model into operations (design spec P3.4 contract 6): the arguments are checked
/// against the tool's schema first, and a call that fails there becomes no operation at all. A call that
/// changes a file is first computed in the read-only tier; what that dry run finds is what an approver is shown
/// and what is recorded before the change is made.
/// </summary>
internal sealed class ToolCallRunner
{
    /// <summary>The label under which an approver is shown each origin a call may reach (§7.6, "Authority").</summary>
    public const string NetworkDestinationLabel = "Network destination";

    private readonly ExecutionScope _scope;
    private readonly OperationExecutor _executor;
    private readonly Dictionary<string, Sha256Digest> _applied = new(StringComparer.Ordinal);

    /// <summary>Only changes made in this model response may explain a difference from its recorded preconditions.</summary>
    public void BeginAnswer() => _applied.Clear();

    public ToolCallRunner(ExecutionScope scope, OperationExecutor executor)
    {
        _scope = scope;
        _executor = executor;
    }

    /// <summary>What the turn's structure says of each call before it runs: an Ultra turn's steps (parallel subagents of 2026-12-03); none otherwise.</summary>
    public ICallGate? Gate { get; init; }

    /// <summary>The request for the dry run of a file change: it only reads, in the read-only tier.</summary>
    public static OperationRequest DryRun(PreparedToolCall call, string callId, ReadOnlyMemory<byte> arguments) => new(
        call.Entry.Name + ".preview",
        call.Entry,
        callId,
        arguments,
        ToolEffect.Read,
        ContainmentTier.ReadOnly,
        MutatesWorkspace: false,
        call.Entry.TimeoutMsDefault,
        new Dictionary<string, string>(StringComparer.Ordinal),
        Target: null,
        Describe: static () => []);

    public async Task RunAsync(ToolCallBlock call, CancellationToken cancellationToken)
    {
        // The call runs exactly as it was recorded (review of 2026-12-10): its result is found again by these arguments, so a
        // precondition put in here, from a state an earlier call of the same answer left, ran a call the model was told was refused.
        if (call.Id.Length is 0 or > 256 || !_scope.Ports.Catalog.TryPrepare(call.Name, call.Arguments, out PreparedToolCall? prepared, out _))
        {
            return;
        }

        ToolCatalogEntry entry = prepared.Entry;
        if (_scope.Hidden.Contains(entry.Name) && !ShownTools.Accepted(entry.Name, _scope.Record))
        {
            // A tool the model is not shown now (row D-P8-102): refused as a step's gate refuses, with why and what to use instead.
            await _executor.RunAsync(Goals.BudgetGate.Refused(prepared, call.Id, new Domain.Errors.ToolException(Domain.Errors.ErrorCodes.ToolUnknown, ShownTools.Why(entry.Name, _scope.Record.ActiveGoal is { } goal && Domain.StateMachines.GoalMachine.IsPlanned(goal.Phase), ShownTools.Follows(_scope.Record)))), cancellationToken).ConfigureAwait(false);
            return;
        }

        if (await Goals.BudgetGate.StalledAsync(_scope.Journal, _scope.Ports.Time).ConfigureAwait(false) is { } stalled)
        {
            // A goal that stalled, or whose time is up, runs nothing more; the call is refused, and asks nobody (plan revision 47, R1, R4).
            await _executor.RunAsync(Goals.BudgetGate.Refused(prepared, call.Id, stalled), cancellationToken).ConfigureAwait(false);
            return;
        }

        if (Gate?.Refusal(call, prepared) is { } notInThisStep)
        {
            // The turn's structure does not take this call now: refused as a stalled goal's is, asking nobody.
            await _executor.RunAsync(Goals.BudgetGate.Refused(prepared, call.Id, notInThisStep), cancellationToken).ConfigureAwait(false);
            return;
        }

        // A call the session saw twice with the same result is not run again; any other is watched until its outcome (plan revision 47, R8 to R11).
        (Goals.GuardKey? watched, bool refused) = await new Goals.RepetitionGuard(_scope, _executor).BeforeAsync(call, prepared, cancellationToken).ConfigureAwait(false);
        if (refused)
        {
            return;
        }

        if (watched is not null)
        {
            _scope.Journal.Guard.Expect(watched);
        }

        try
        {
            await RunWatchedAsync(call, prepared, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _scope.Journal.Guard.Forget();
        }
    }

    private async Task RunWatchedAsync(ToolCallBlock call, PreparedToolCall prepared, CancellationToken cancellationToken)
    {
        ToolCatalogEntry entry = prepared.Entry;
        if (await RunOwnAsync(call, prepared, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        if (entry.MutatesWorkspace && _scope.Record.ActiveGoal is { Phase: GoalPhase.Verifying } verifying)
        {
            // A change ends the goal's verification and resumes its work (plan revision 43, R6).
            await _scope.Journal.AppendAsync(new GoalExecuting(verifying.Id)).ConfigureAwait(false);
        }

        (bool ready, TargetChange? target, string? diff) = await PreviewAsync(prepared, call.Id, cancellationToken).ConfigureAwait(false);
        if (!ready)
        {
            return;
        }

        // A task state's file: references are checked against the files, contained and read-only, before the call runs (revision 36, K4).
        IReadOnlyDictionary<string, string?>? verified = null;

        // The steps a todo call marks done are judged by their files as they are now (2026-12-10).
        Goals.StepFacts? steps = entry.Name is KernelTools.Todo ? await new Goals.StepGate(_scope, _executor).PrepareAsync(call.Id, call.Arguments, cancellationToken).ConfigureAwait(false) : null;
        if (entry.Name is KernelTools.Episode && call.Arguments.TryGetProperty("query", out JsonElement query) && query.ValueKind == JsonValueKind.String)
        {
            // A search checks the files its best matches cite, contained and read-only, before it runs (revision 38, R6).
            verified = await HealthAsync(call.Id, query.GetString()!, cancellationToken).ConfigureAwait(false);
        }
        else if (entry.Name is KernelTools.TaskState or KernelTools.Memory or KernelTools.Episode && KernelTools.FileReferences(call.Arguments) is { Count: > 0 } files)
        {
            verified = await VerifyAsync(KernelTools.VerifyKind, call.Id, files, cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        ContainmentTier tier = _scope.TierFor(entry.Effect, entry.MinTier);
        if (FullRights.StartsWithOwnersRights(_scope.Mode, entry.Name, tier, _scope.CurrentEnvironment.Tiers.Contains(ContainmentTier.HostControl)))
        {
            tier = ContainmentTier.HostControl;
        }

        var request = new OperationRequest(
            entry.Name,
            entry,
            call.Id,
            prepared.ArgsCanonical,
            entry.Effect,
            tier,
            entry.MutatesWorkspace,
            prepared.TimeoutMs,
            prepared.RuleArguments,
            target,
            () => [.. _scope.Ports.Catalog.Describe(prepared, _scope.Environment, diff), .. Destinations(prepared.Origins)],
            prepared.PreviewArgsCanonical,
            prepared.Origins,
            _scope.Ports.Catalog.CommandDigest(prepared, _scope.Environment))
        {
            VerifiedFiles = verified,
            Steps = steps,
            DurableState = prepared.DurableState,
            HostArguments = WithHostAdded(entry.Name, prepared.ArgsCanonical, target),
        };
        OperationRecord ran = await _executor.RunAsync(request, cancellationToken).ConfigureAwait(false);

        if (ran is { Kind: "write" or EditTool, State: OperationState.Succeeded, Effect: EffectCertainty.Committed, TargetIntended: { } after }
            && target is not null && after == target.After)
        {
            _applied[target.Path] = after;
        }

        // A command the sandbox stopped is offered again with the user's full rights, as the level allows (2026-12-03).
        ran = await new FullRights(_scope, _executor).AfterAsync(request, ran, cancellationToken).ConfigureAwait(false);

        // A command that is a step's check records how the step stands (2026-12-10).
        await Goals.StepChecks.AfterAsync(_scope, _executor, call, ran, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The calls that go their own way rather than the general one: a <c>complete</c> that cannot commit, a plan, a
    /// check. True when <paramref name="call"/> was one of them and has been run.
    /// </summary>
    private async Task<bool> RunOwnAsync(ToolCallBlock call, PreparedToolCall prepared, CancellationToken cancellationToken)
    {
        switch (prepared.Entry.Name)
        {
            case KernelTools.Complete when Goals.CompleteCalls.Refusal(_scope.Record, call.Arguments) is { } notNow:
                // Only a goal that is being verified commits; any other call asks nobody and runs nothing (plan revision 46, T1).
                await _executor.RunAsync(Goals.CompleteCalls.Refused(prepared, call.Id, notNow), cancellationToken).ConfigureAwait(false);
                return true;
            case KernelTools.Memory when Memory.MemoryCalls.Off(_scope.Options, call.Arguments) is { } off:
                // The owner turned this memory off in Settings: nothing is written and nobody is asked (owner memory of 2026-12-12).
                await _executor.RunAsync(Goals.BudgetGate.Refused(prepared, call.Id, off), cancellationToken).ConfigureAwait(false);
                return true;
            case KernelTools.SubmitSummary:
                // A summary is asked for by the harness alone, in a request of its own (plan revision 48, C7).
                await _executor.RunAsync(Goals.BudgetGate.Refused(prepared, call.Id, new Domain.Errors.ToolException(Domain.Errors.ErrorCodes.SummaryNotAsked, "submit_summary is answered only when the harness asks for a summary of the conversation; nothing was recorded. Go on with the work.")), cancellationToken).ConfigureAwait(false);
                return true;
            case KernelTools.Repo when !_scope.CurrentEnvironment.Interpreters.Any(static program => string.Equals(program.Shell, KernelTools.GitPinned, StringComparison.Ordinal)):
                // git.exe is pinned from the toolchain grants at the session's first repo call; without it nothing runs (plan revision 49, E2).
                _scope.AddPrograms(await _scope.Ports.ToolHost.PinProgramsAsync(_scope.Record.SessionId, _scope.Record.WorkspaceId, [KernelTools.GitProgram], cancellationToken).ConfigureAwait(false));
                if (_scope.CurrentEnvironment.Interpreters.Any(static program => string.Equals(program.Shell, KernelTools.GitPinned, StringComparison.Ordinal)))
                {
                    return false;
                }

                await _executor.RunAsync(Goals.BudgetGate.Refused(prepared, call.Id, new Domain.Errors.ToolException(Domain.Errors.ErrorCodes.VerifierUnavailable, "repo reads the repository with git.exe, which is in no toolchain granted to this session; nothing was run. Work from the files themselves (read, grep, find), or ask the user to grant Git's toolchain (ag1s toolchain detect, then ag1s toolchain grant <dir>).")), cancellationToken).ConfigureAwait(false);
                return true;
            case KernelTools.SubmitPlan:
                // A plan is submitted for the user's answer, only while the goal is planned (plan revision 43, G4).
                await new Goals.PlanCalls(_scope, _executor).RunAsync(call, prepared, cancellationToken).ConfigureAwait(false);
                return true;
            case KernelTools.Task:
                // The policy is told the profile's reach; a resumption names an interrupted child (plan revision 52, T1, T10).
                await _executor.RunAsync(Subagents.TaskRequests.Request(_scope, call, prepared) with { Child = Gate?.OrderFor(call) }, cancellationToken).ConfigureAwait(false);
                return true;
            case KernelTools.McpSearch or KernelTools.McpCall:
                // A call's effect and tier are its grant's; without one it reaches no server (plan revision 112, C11).
                await _executor.RunAsync(await Mcp.McpCalls.RequestAsync(_scope, call, prepared, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
                return true;
            case KernelTools.GitHub when GitHub.GitHubGitCalls.IsGit(prepared):
                // Push, fetch, pull and clone: git in the container and the Host's exchange with github.com (GitHub stage 2).
                await new GitHub.GitHubGitCalls(_scope, _executor).RunAsync(call, prepared, cancellationToken).ConfigureAwait(false);
                return true;
            case KernelTools.GitHub:
                // The Host sends it with the token; a write is asked about at every call (plan revision 114, C13).
                await _executor.RunAsync(GitHub.GitHubCalls.Request(_scope, call, prepared), cancellationToken).ConfigureAwait(false);
                return true;
            case KernelTools.Job:
                // Each action has its own effect, and a start's intent is journaled before it leaves (plan revision 51, J1, J2).
                await new JobCalls(_scope, _executor).RunAsync(call, prepared, cancellationToken).ConfigureAwait(false);
                return true;
            case Skills.SkillReads.ReadTool when Skills.SkillOrder.Of(call.Arguments) is { } skill:
                // A skill is read by the Kernel from the Host, never by the tool host (skills of 2026-12-10).
                await _executor.RunAsync(Skills.SkillReads.Request(_scope, call, prepared, skill), cancellationToken).ConfigureAwait(false);
                return true;
            case KernelTools.Check:
                // The model names a verifier; the Kernel resolves and binds what runs (plan revision 40, C3).
                await new Verification.CheckCalls(_scope, _executor).RunAsync(call, prepared, cancellationToken).ConfigureAwait(false);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// The dry run of a task state's <c>file:</c> references: the tool host's <c>digest</c>, in tier T1, hashes each
    /// file through the workspace handle. Returns each path's digest, null for a path with no file; null when the dry
    /// run did not succeed, and then the call is refused as unresolved.
    /// </summary>
    private Task<IReadOnlyDictionary<string, string?>?> VerifyAsync(string kind, string callId, IReadOnlyList<(string Path, string Sha256)> files, CancellationToken cancellationToken) =>
        FileDigests.RunAsync(_scope, _executor, kind, callId, files.Select(static file => file.Path), cancellationToken);

    /// <summary>
    /// The freshness check of request <paramref name="number"/> (plan revision 38, S6): the same contained read-only
    /// <c>digest</c> run, over every file the tail names. Each request's check is its own operation, so one never
    /// stands in for another.
    /// </summary>
    public Task<IReadOnlyDictionary<string, string?>?> FreshnessAsync(int number, IReadOnlyList<(string Path, string Sha256)> files, CancellationToken cancellationToken) =>
        VerifyAsync(KernelTools.FreshnessKind, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"freshness:{number}"), files, cancellationToken);

    /// <summary>
    /// The health of the files the best closed episodes for <paramref name="query"/> cite (plan revision 38, R6): one
    /// contained read-only <c>digest</c> run; null when they cite none or the run did not succeed, and then no episode
    /// gains or loses for its files.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string?>?> HealthAsync(string callId, string query, CancellationToken cancellationToken)
    {
        IReadOnlyList<Domain.Ports.ClosedEpisode> corpus = await _scope.Ports.Reader.ListClosedEpisodesAsync(_scope.Record.WorkspaceId, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<(string Path, string Sha256)> files = Episodes.EpisodeRanking.Files(Episodes.EpisodeRanking.Best(query, corpus));
        return files.Count == 0 ? null : await VerifyAsync(KernelTools.HealthKind, callId, files, cancellationToken).ConfigureAwait(false);
    }

    private ReadOnlyMemory<byte>? WithHostAdded(string tool, ReadOnlyMemory<byte> arguments, TargetChange? previewed) =>
        HostArguments(_scope.Ports.HostAdded?.Invoke(tool) ?? [], tool, arguments, previewed);

    /// <summary>
    /// The arguments the tool host is sent for the change itself: the call's, with each member the Host adds
    /// (<see cref="KernelPorts.HostAdded"/>) that the call did not set, canonical; null when nothing is added or taken out.
    /// <c>preview</c> and <c>previewedSha256</c> are the Kernel's alone (2026-12-11): whatever the arguments hold of them is taken out,
    /// and <c>previewedSha256</c> is put back only as the dry run found it. The schema the model is shown refuses both already; this holds
    /// whatever reaches this point, so the change made is never on a state the call itself named, nor a dry run in place of the change.
    /// </summary>
    internal static ReadOnlyMemory<byte>? HostArguments(IReadOnlyList<KeyValuePair<string, string>> hostAdded, string tool, ReadOnlyMemory<byte> arguments, TargetChange? previewed)
    {
        using JsonDocument model = JsonDocument.Parse(arguments);
        IReadOnlyList<KeyValuePair<string, string>> added = [.. hostAdded.Where(pair => !KernelOwned(pair.Key) && !model.RootElement.TryGetProperty(pair.Key, out _)), .. Previewed(tool, arguments, previewed)];
        bool owned = model.RootElement.EnumerateObject().Any(static member => KernelOwned(member.Name));
        if (added.Count == 0 && !owned)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (JsonProperty member in model.RootElement.EnumerateObject().Where(static member => !KernelOwned(member.Name)))
            {
                member.WriteTo(writer);
            }

            foreach ((string name, string value) in added)
            {
                writer.WriteString(name, value);
            }

            writer.WriteEndObject();
        }

        return CanonicalJson.Canonicalize(buffer.ToArray());
    }

    /// <summary>
    /// For an <c>edit</c> whose dry run found the file in another state than the call expects (2026-12-11): the state the dry run found,
    /// which the tool host then requires, so that an edit made on a file that changed since the session saw it is the change that was
    /// shown and approved, and the state recorded when the operation starts is the one it is made on. Nothing otherwise.
    /// </summary>
    private static IEnumerable<KeyValuePair<string, string>> Previewed(string tool, ReadOnlyMemory<byte> arguments, TargetChange? previewed)
    {
        if (!string.Equals(tool, EditTool, StringComparison.Ordinal) || previewed?.Before is not { } seen)
        {
            yield break;
        }

        string hex = Convert.ToHexStringLower(seen.ToArray());
        using JsonDocument model = JsonDocument.Parse(arguments);
        if (!model.RootElement.TryGetProperty("expectedSha256", out JsonElement expected) || !string.Equals(expected.GetString(), hex, StringComparison.Ordinal))
        {
            yield return new KeyValuePair<string, string>("previewedSha256", hex);
        }
    }

    private async Task<(bool Ready, TargetChange? Target, string? Diff)> PreviewAsync(PreparedToolCall prepared, string callId, CancellationToken cancellationToken)
    {
        if (prepared.PreviewArgsCanonical is not { } preview)
        {
            return (true, null, null);
        }

        OperationRecord dryRun = await _executor.RunAsync(DryRun(prepared, callId, preview), cancellationToken).ConfigureAwait(false);
        if (dryRun is not { State: OperationState.Succeeded, ResultDigest: { } digest })
        {
            return (false, null, null);
        }

        ToolReceipt receipt = await ReceiptStore.LoadAsync(_scope.Ports.Blobs, digest, cancellationToken).ConfigureAwait(false);
        if (prepared.Entry.Name is EditTool && !MatchesVersion(prepared.ArgsCanonical, receipt.Target))
        {
            var conflict = new Domain.Errors.ToolException(Domain.Errors.ErrorCodes.PathCasMismatch,
                "The file changed since the last read or write. The same text could now belong to a different section. "
                + "Nothing was changed by this edit. Use read, wait for its result, then confirm the intended location before editing. Omit expectedSha256.");
            await _executor.RunAsync(Goals.BudgetGate.Refused(prepared, callId, conflict), cancellationToken).ConfigureAwait(false);
            return (false, null, null);
        }

        string? diff = await ReceiptStore.ReadStreamTextAsync(_scope.Ports.Blobs, receipt, ToolStreams.Diff, cancellationToken).ConfigureAwait(false);
        return (true, receipt.Target, diff);
    }

    // Calls in the same answer were recorded together. Consecutive edits to the same path can
    // build on each other, but a preview, a same-batch read or a shell invocation never grants
    // that exception. The tool host still compares the exact previewed bytes at commit time.
    private bool MatchesVersion(ReadOnlyMemory<byte> arguments, TargetChange? target)
    {
        if (target is not { Before: { } current, After: not null })
        {
            return false;
        }

        using JsonDocument model = JsonDocument.Parse(arguments);
        return model.RootElement.TryGetProperty("expectedSha256", out JsonElement expected)
            && expected.ValueKind == JsonValueKind.String
            && (string.Equals(expected.GetString(), Convert.ToHexStringLower(current.ToArray()), StringComparison.Ordinal)
                || (_applied.TryGetValue(target.Path, out Sha256Digest prior) && prior == current));
    }

    private const string EditTool = "edit";

    private static bool KernelOwned(string member) => member is "preview" or "previewedSha256";

    /// <summary>One field per origin, after the tool's own fields: what the call can reach is part of what is approved.</summary>
    internal static IEnumerable<ApprovalField> Destinations(IReadOnlyList<string>? origins) =>
        (origins ?? []).Select(static origin => new ApprovalField(NetworkDestinationLabel, origin));
}
