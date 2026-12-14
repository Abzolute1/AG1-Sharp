using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Context.Compaction;

/// <summary>
/// One summarising compaction, rung R7 (design spec P4.4 contract 13; plan revision 48,
/// design notes C4 to C11, R1 to R3). The model is asked for a summary of the
/// conversation up to the cut, at most twice; a summary that leaves an open obligation out, copies an instruction,
/// names a file that is not there or saves too little is rejected, and then the harness builds its own checkpoint.
/// The accepted summary is recorded as the harness's operation, reserved, checked again, and activated in a batch
/// that expects the stream exactly as the reservation captured it. The originals stay in the journal.
/// </summary>
internal sealed class Compactor
{
    /// <summary>The harness's own operation that records an accepted summary (R1, R3).</summary>
    public const string SummaryKind = "compaction.summary";

    /// <summary>The harness's own check of a summary's files (C8).</summary>
    public const string FilesKind = "compaction.files";

    /// <summary>
    /// What a rejection for files that are not there says of the shape a file reference has (live smoke of 2026-12-03): a model that wrote
    /// a range is told what is wanted, not only what is missing. The check itself is not loosened.
    /// </summary>
    public const string FileRefShape = "(each fileRefs item is exactly one workspace-relative path to one file: no ranges such as 'a.txt to c.txt', no wildcards, no prose)";

    /// <summary>The stream of the summary's artifact.</summary>
    public const string Selector = "summary";

    /// <summary>The tool a checkpoint's artifact names: the harness's, not the model's (C9).</summary>
    public const string CheckpointTool = "compaction.checkpoint";

    /// <summary>The most estimated tokens kept verbatim (C5).</summary>
    public const int KeepTokens = 20_000;

    private readonly ExecutionScope _scope;
    private readonly OperationExecutor _executor;
    private readonly ContextAssembler _assembler;

    public Compactor(ExecutionScope scope, OperationExecutor executor, ContextAssembler assembler)
    {
        _scope = scope;
        _executor = executor;
        _assembler = assembler;
    }

    private SessionRecord Record => _scope.Record;

    private KernelPorts Ports => _scope.Ports;

    /// <summary>
    /// Tries one compaction for request <paramref name="request"/> of the turn, as <paramref name="compiled"/> was compiled; true when one was
    /// activated, so that the request is compiled again (C4).
    /// </summary>
    public async Task<bool> TryAsync(CompiledContext compiled, int request, CancellationToken cancellationToken)
    {
        if (Record.OpenCompaction is not null)
        {
            return false;
        }

        long requestTokens = compiled.Compiled.Stats.EstimatedTokens;
        string tail = ((TailMessage)compiled.Request.Messages[^1]).Text;
        int keep = Math.Min(KeepTokens, _scope.Options.Context.WindowTokens / 4);
        long cut = _assembler.Compaction.CutFor(keep);
        if (cut < 1 || cut <= (Record.Compaction?.CutSeq ?? 0))
        {
            return false;
        }

        // Even a summary of nothing could not save enough: no model request is spent on it (C8).
        if (_assembler.Compaction.TokensUpTo(cut) < Math.Max(1_024, requestTokens / 5))
        {
            return false;
        }

        // What the summary covers is the projection the request was compiled to, with what its markers archived (V14, X4).
        CompactionView view = _assembler.Compaction;
        IReadOnlyList<ModelMessage> input = await SummaryInput.ReadAsync(compiled, cut, Record, Ports.Blobs, _scope.Options.Renderer, view.Boundary, cancellationToken).ConfigureAwait(false) ?? view.Before(cut);
        IReadOnlyList<string> required = SummaryChecks.Required(Record);
        (Candidate? accepted, bool advanced) = await SummariseAsync(input, compiled.Memory, cut, required, requestTokens, tail, cancellationToken).ConfigureAwait(false);
        if (advanced)
        {
            return false;
        }

        accepted ??= Checkpoint(cut, required, requestTokens, await SummaryCheckpoint.PreviousAsync(Record, Ports.Blobs, cancellationToken).ConfigureAwait(false));
        return accepted is not null && await ActivateAsync(accepted, cut, request, requestTokens, Trajectory(compiled, cut), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A summary of <paramref name="input"/> that passed its checks (C8, C9): asked at most twice in one request when it fits the window as
    /// any request must (V14); otherwise, or once the provider found that request too long, asked in parts that each fit, whose summaries the
    /// harness puts together item by item. Null when none passed; advanced when the session moved on meanwhile.
    /// </summary>
    private async Task<(Candidate? Summary, bool Advanced)> SummariseAsync(IReadOnlyList<ModelMessage> input, WorkingMemory memory, long cut, IReadOnlyList<string> required, long requestTokens, string tail, CancellationToken cancellationToken)
    {
        CompactionView view = _assembler.Compaction;
        long head = view.TokensOf(SystemPrompt.Text) + view.TokensOf(_scope.Options.Renderer.SummaryInstruction(required, "x").Text) + view.TokensOf(_scope.Options.Renderer.SummaryPart(99, 99).Text) + HeadOfTools();
        long room = memory.Window - memory.Output - memory.Margin - head;
        List<List<ModelMessage>>? parts = SummaryInput.Parts(input, room, view.TokensOf);
        if (parts is null)
        {
            return (null, false);
        }

        if (parts.Count == 1)
        {
            string? wrong = null;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                SummaryAsker.Answer answer = await AskAsync(input, wrong, part: null, cancellationToken).ConfigureAwait(false);
                if (answer.Advanced || answer.Overflowed)
                {
                    // Too long for the provider after all (the reference's retry.rs): the same input, in parts.
                    return answer.Advanced ? (null, true) : await InPartsAsync(SummaryInput.Split(parts[0]) is { } halves ? [halves.First, halves.Second] : [], 1, cut, required, requestTokens, tail, cancellationToken).ConfigureAwait(false);
                }

                if (answer.Response is not { } response)
                {
                    // The request could not be made or failed: the checkpoint follows, without asking again.
                    return (null, false);
                }

                Asked asked = response.ToolCalls.FirstOrDefault(static call => string.Equals(call.Name, KernelTools.SubmitSummary, StringComparison.Ordinal)) is { } call
                    ? await CheckAsync(call.Arguments, call.Id, cut, required, requestTokens, tail, cancellationToken).ConfigureAwait(false)
                    : new Asked(null, "you did not call submit_summary");
                if (asked.Summary is not null || asked.Wrong is null)
                {
                    return (asked.Summary, false);
                }

                wrong = asked.Wrong;
            }

            return (null, false);
        }

        return await InPartsAsync(parts, 0, cut, required, requestTokens, tail, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Each of <paramref name="parts"/> summarised on its own, in order; a part the provider finds too long split in two, at most
    /// <see cref="SummaryInput.MaxSplits"/> times in all; the summaries put together and checked as one (V14).
    /// </summary>
    private async Task<(Candidate? Summary, bool Advanced)> InPartsAsync(List<List<ModelMessage>> parts, int splits, long cut, IReadOnlyList<string> required, long requestTokens, string tail, CancellationToken cancellationToken)
    {
        var summaries = new List<JsonElement>();
        for (int at = 0; at < parts.Count; at++)
        {
            SummaryAsker.Answer answer = await AskAsync(parts[at], wrong: null, (at + 1, parts.Count), cancellationToken).ConfigureAwait(false);
            if (answer.Advanced)
            {
                return (null, true);
            }

            if (answer.Overflowed && splits < SummaryInput.MaxSplits && SummaryInput.Split(parts[at]) is { } halves)
            {
                parts.RemoveAt(at);
                parts.InsertRange(at, [halves.First, halves.Second]);
                splits++;
                at--;
                continue;
            }

            if (answer.Response?.ToolCalls.FirstOrDefault(static call => string.Equals(call.Name, KernelTools.SubmitSummary, StringComparison.Ordinal)) is not { } call
                || !Ports.Catalog.TryPrepare(KernelTools.SubmitSummary, call.Arguments, out _, out _))
            {
                return (null, false);
            }

            summaries.Add(call.Arguments.Clone());
        }

        if (summaries.Count == 0)
        {
            return (null, false);
        }

        Asked combined = await CheckAsync(SummaryInput.Combine(summaries), "parts", cut, required, requestTokens, tail, cancellationToken).ConfigureAwait(false);
        return (combined.Summary, false);
    }

    /// <summary>Asks once: the messages, the instruction last, and for a part a line before them that says which part it is.</summary>
    private Task<SummaryAsker.Answer> AskAsync(IReadOnlyList<ModelMessage> messages, string? wrong, (int Part, int Parts)? part, CancellationToken cancellationToken)
    {
        CompactionView view = _assembler.Compaction;
        UserMessage instruction = _scope.Options.Renderer.SummaryInstruction(SummaryChecks.Required(Record), wrong);
        ModelMessage[] request = part is { } which ? [_scope.Options.Renderer.SummaryPart(which.Part, which.Parts), .. messages, instruction] : [.. messages, instruction];
        long estimate = view.TokensOf(SystemPrompt.Text) + HeadOfTools() + request.Sum(view.TokensOf);
        return new SummaryAsker(_scope).AskAsync(request, estimate, cancellationToken);
    }

    /// <summary>The estimated tokens of the one tool a summary request offers.</summary>
    private long HeadOfTools()
    {
        ToolCatalogEntry entry = Ports.Catalog.Entries.First(static candidate => string.Equals(candidate.Name, KernelTools.SubmitSummary, StringComparison.Ordinal));
        return _assembler.Compaction.TokensOf(System.Text.Encoding.UTF8.GetString(ModelCodec.EncodeTools([entry.ToDefinition()])));
    }

    /// <summary>
    /// The archive of what a summary up to <paramref name="cut"/> stands for (X4): every message and marker of the projection
    /// <paramref name="compiled"/> was compiled to up to the cut, as it was sent; null when the compile left no projection to read.
    /// </summary>
    private Archive? Trajectory(CompiledContext compiled, long cut)
    {
        if (compiled.Result is not { } result)
        {
            return null;
        }

        var markers = new Dictionary<ModelMessage, Marker>(ReferenceEqualityComparer.Instance);
        foreach (Marker marker in result.Markers)
        {
            markers[marker.Form.Message!] = marker;
        }

        IEnumerable<ArchiveLine> lines = Enumerable.Range(0, Math.Min(result.Projection.Count, result.Positions.Count)).Where(at => result.Positions[at] <= cut)
            .Select(at => markers.TryGetValue(result.Projection[at], out Marker? marker)
                ? Archive.Line(marker.BeforeSeq, marker.Kind, marker.Form.Message!)
                : Archive.Line(result.Positions[at], result.Projection[at]));
        return Archive.Of(_assembler.Compaction.Boundary, Archive.Trajectory, 1, lines);
    }

    /// <summary>The checks of C8, in order, on a summary's arguments; the first set of problems found is what the retry is told.</summary>
    private async Task<Asked> CheckAsync(JsonElement arguments, string callId, long cut, IReadOnlyList<string> required, long requestTokens, string tail, CancellationToken cancellationToken)
    {
        if (!Ports.Catalog.TryPrepare(KernelTools.SubmitSummary, arguments, out PreparedToolCall? prepared, out ToolFailure? refused))
        {
            return new Asked(null, "the arguments of submit_summary were refused: " + refused.Message);
        }

        List<string> problems = [.. SummaryChecks.Problems(arguments, required, SystemPrompt.Text, tail, SummaryChecks.Aliases(Record))];
        string[] files = [.. SummaryChecks.Strings(arguments, "fileRefs").Select(SummaryChecks.FilePath).Distinct(StringComparer.Ordinal)];
        if (files.Length > 0 && await MissingFilesAsync(callId, files, cancellationToken).ConfigureAwait(false) is { Count: > 0 } missing)
        {
            problems.Add("these files are not in the workspace: " + string.Join(", ", missing) + " " + FileRefShape);
        }

        var candidate = new Candidate(prepared, SummaryChecks.Render(arguments), Checkpoint: false);
        if (!SavesEnough(candidate, cut, requestTokens))
        {
            problems.Add("it would not shorten the request by at least max(1,024 tokens, 20 %)");
        }

        return problems.Count == 0 ? new Asked(candidate, null) : new Asked(null, string.Join("; ", problems));
    }

    /// <summary>
    /// The checkpoint the harness builds from the journal's records when no summary was accepted (C9; audit of
    /// 2026-12-02, G13): the objective; where the work stands, from the focus; the next steps, from the focus's next
    /// action and the open todo items; the active task-state entries as the decisions and findings; every open item by id;
    /// and the evidence; and what the summary before it kept. Null when it saves too little.
    /// </summary>
    private Candidate? Checkpoint(long cut, IReadOnlyList<string> required, long requestTokens, JsonElement? previous)
    {
        JsonElement summary = SummaryCheckpoint.Build(Record, required, previous);
        if (!Ports.Catalog.TryPrepare(KernelTools.SubmitSummary, summary, out PreparedToolCall? prepared, out _))
        {
            return null;
        }

        var candidate = new Candidate(prepared, SummaryChecks.Render(summary), Checkpoint: true);
        return SavesEnough(candidate, cut, requestTokens) ? candidate : null;
    }

    /// <summary>Whether activating <paramref name="candidate"/> shortens the request by at least max(1,024 tokens, 20 %) (C8).</summary>
    private bool SavesEnough(Candidate candidate, long cut, long requestTokens) => Saved(candidate, cut) >= Math.Max(1_024, requestTokens / 5);

    /// <summary>The estimated tokens activating <paramref name="candidate"/> takes off the request.</summary>
    private long Saved(Candidate candidate, long cut) =>
        _assembler.Compaction.TokensUpTo(cut) - _assembler.Compaction.TokensOf(new CompactionSummary("art", cut, candidate.Text, candidate.Checkpoint, _assembler.Compaction.PinnedFor(cut)));

    /// <summary>
    /// R1's steps 2 to 5: the summary recorded, its artifact and the reservation, the re-check, the activation. The activation's
    /// batch holds the rebase it is (audit 2026-12-02, V2): every message up to the cut leaves the projection, so the first
    /// changed index is 0, and the compile of <paramref name="request"/> that follows is the rebased one.
    /// </summary>
    private async Task<bool> ActivateAsync(Candidate candidate, long cut, int request, long requestTokens, Archive? trajectory, CancellationToken cancellationToken)
    {
        PreparedToolCall prepared = candidate.Prepared;
        var recording = new OperationRequest(
            SummaryKind,
            prepared.Entry,
            "compaction-" + Record.Version.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            prepared.ArgsCanonical,
            ToolEffect.StateOnly,
            ContainmentTier.ReadOnly,
            MutatesWorkspace: false,
            prepared.Entry.TimeoutMsDefault,
            prepared.RuleArguments,
            Target: null,
            Describe: static () => []);
        OperationRecord recorded = await _executor.RunAsync(recording, cancellationToken).ConfigureAwait(false);
        if (recorded.State != OperationState.Succeeded)
        {
            return false;
        }

        BlobReference content = await ReceiptStore.StoreAsync(Ports.Blobs, prepared.ArgsCanonical).ConfigureAwait(false);
        var artifact = new ArtifactRecorded(
            ArtifactId.New(Ports.Ids), ArtifactKind.Output, content.Digest, content.Size, candidate.Checkpoint ? CheckpointTool : KernelTools.SubmitSummary, recorded.Id, Selector: Selector);
        var compaction = CompactionId.New(Ports.Ids);
        string profile = _scope.Options.ModelProfile;
        Sha256Digest prompt = SystemPrompt.Digest;

        // The archive of what the summary stands for goes with the summary (X4), unless a compaction tried before recorded the same bytes.
        var pending = new PendingRecords([]);
        EventPayload[] archived = trajectory is null ? [] : [.. Archive.Records([trajectory], Record.Shelf, _scope.TurnId, pending)];
        await Task.WhenAll(pending.Blobs.Select(bytes => ReceiptStore.StoreAsync(Ports.Blobs, bytes))).ConfigureAwait(false);
        ArtifactId? trajectoryId = trajectory is null ? null : ArtifactId.Parse(trajectory.ArtifactId);

        // The reservation is the batch's last event, so the version it captures is the stream's after it (C6).
        await _scope.Journal.AppendAsync([.. archived, artifact, new CompactionReserved(compaction, Record.Version.Value + archived.Length + 2, Record.PolicyRevision, profile, prompt)]).ConfigureAwait(false);
        (PolicyDocument policy, _) = await PolicyReader.LoadAsync(Ports.Reader, cancellationToken).ConfigureAwait(false);
        string? changed = policy.Revision != Record.PolicyRevision ? "the policy changed since the compaction was reserved"
            : !string.Equals(profile, _scope.Options.ModelProfile, StringComparison.Ordinal) ? "the model profile changed since the compaction was reserved"
            : prompt != SystemPrompt.Digest ? "the system prompt changed since the compaction was reserved"
            : null;
        if (changed is not null)
        {
            await _scope.Journal.AppendAsync(new CompactionAbandoned(compaction, changed)).ConfigureAwait(false);
            return false;
        }

        try
        {
            long after = Math.Max(0, requestTokens - Saved(candidate, cut));
            await _scope.Journal.AppendAsync(
                new CompactionActivated(compaction, artifact.ArtifactId, cut, cut + 1, _assembler.Compaction.PinnedFor(cut), trajectoryId),
                new ContextRebased(_scope.TurnId, request, RebaseReason.CompactionActivated, 0, requestTokens, after)).ConfigureAwait(false);
        }
        catch (JournalException)
        {
            // The stream advanced since the reservation, or the journal refused the cut: nothing changes (C10).
            await _scope.Journal.RefreshAsync().ConfigureAwait(false);
            await _scope.Journal.AppendAsync(new CompactionAbandoned(compaction, "the session advanced since the compaction was reserved")).ConfigureAwait(false);
            return false;
        }

        _assembler.UseSummary(new CompactionSummary(TypedId.Format(artifact.ArtifactId), cut, candidate.Text, candidate.Checkpoint, _assembler.Compaction.PinnedFor(cut), trajectory?.ArtifactId));
        return true;
    }

    /// <summary>
    /// After a restart, the summary of the session's activated compaction, read back from its artifact (C3); nothing
    /// when there is none.
    /// </summary>
    public static async Task LoadAsync(SessionRecord record, ContextAssembler assembler, IBlobStore blobs, CancellationToken cancellationToken)
    {
        if (record.Compaction is not { } compaction || record.Shelf.Artifact(compaction.Summary) is not { } artifact)
        {
            assembler.UseSummary(null);
            return;
        }

        using JsonDocument summary = JsonDocument.Parse(await ReceiptStore.ReadAsync(blobs, artifact.Sha256, cancellationToken).ConfigureAwait(false));
        assembler.UseSummary(new CompactionSummary(
            TypedId.Format(artifact.ArtifactId), compaction.CutSeq, SummaryChecks.Render(summary.RootElement), string.Equals(artifact.Tool, CheckpointTool, StringComparison.Ordinal), record.Context.Pinned, record.Context.Trajectory is { } trajectory ? TypedId.Format(trajectory) : null));
    }

    /// <summary>The files of <paramref name="paths"/> the tool host's <c>digest</c>, in T1, finds no file for; all of them when it fails.</summary>
    private async Task<IReadOnlyList<string>> MissingFilesAsync(string callId, string[] paths, CancellationToken cancellationToken)
    {
        // A path the rules refuse is missing on its own: it does not fail the check of the others (live run of 2026-12-04).
        JsonElement arguments = CognitionJson.Build(writer => SummaryCheckpoint.Array(writer, "paths", paths.Where(static path => WorkspacePath.TryParse(path, out _, out _)).Take(KernelTools.MaxDigestPaths)));
        var request = new OperationRequest(
            FilesKind,
            KernelTools.DigestEntry,
            callId,
            System.Text.Encoding.UTF8.GetBytes(arguments.GetRawText()),
            ToolEffect.Read,
            ContainmentTier.ReadOnly,
            MutatesWorkspace: false,
            KernelTools.DigestEntry.TimeoutMsDefault,
            new Dictionary<string, string>(StringComparer.Ordinal),
            Target: null,
            Describe: static () => []);
        OperationRecord checkedFiles = await _executor.RunAsync(request, cancellationToken).ConfigureAwait(false);
        if (checkedFiles is not { State: OperationState.Succeeded, ResultDigest: { } digest })
        {
            return paths;
        }

        ToolReceipt receipt = await ReceiptStore.LoadAsync(Ports.Blobs, digest, cancellationToken).ConfigureAwait(false);
        var found = new HashSet<string>(StringComparer.Ordinal);
        if (receipt.Data.TryGetProperty("files", out JsonElement files) && files.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement file in files.EnumerateArray())
            {
                if (file.TryGetProperty("sha256", out JsonElement sha) && sha.ValueKind == JsonValueKind.String && file.TryGetProperty("path", out JsonElement path))
                {
                    found.Add(path.GetString()!);
                }
            }
        }

        return [.. paths.Where(path => !found.Contains(path))];
    }

    /// <summary>A summary that passed its checks, as the catalog prepared it, and how the marker words it.</summary>
    private sealed record Candidate(PreparedToolCall Prepared, string Text, bool Checkpoint);

    /// <summary>What a summary's checks gave: an accepted summary, or what was wrong with it.</summary>
    private sealed record Asked(Candidate? Summary, string? Wrong);
}
