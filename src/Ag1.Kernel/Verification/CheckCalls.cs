using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Canonical;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Verification;

/// <summary>
/// A <c>check</c> call (P4.4 contract 8; plan revisions 40 and 41, design notes C1 to C6).
/// The Kernel detects the workspace's verifiers in one contained read-only operation, resolves the one the model
/// named to the program the Host pinned, and binds that command into the action digest. Once the check is authorized
/// it takes the <c>content</c> revision, and the tool host runs the bound command and nothing else. The batch that
/// settles the check records, after its outcome, the run's whole output as an artifact and the verification receipt.
/// A check that cannot run is one read-only <c>check.refused</c> operation that carries the refusal.
/// </summary>
internal sealed class CheckCalls
{
    /// <summary>The longest list of leases a check may cite (R3).</summary>
    public const int MaxReleased = 16;

    private readonly ExecutionScope _scope;
    private readonly OperationExecutor _executor;

    public CheckCalls(ExecutionScope scope, OperationExecutor executor)
    {
        _scope = scope;
        _executor = executor;
    }

    private SessionRecord Record => _scope.Record;

    /// <summary>The digest of the argument vector: the AG1-CJ1 form of the program's file name and its arguments (R6).</summary>
    public static Sha256Digest ArgvDigest(string program, IReadOnlyList<string> arguments)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStringValue(program);
            foreach (string argument in arguments)
            {
                writer.WriteStringValue(argument);
            }

            writer.WriteEndArray();
        }

        return Sha256Digest.Compute(CanonicalJson.Canonicalize(buffer.ToArray()));
    }

    /// <summary>
    /// What the tool host's <c>check</c> receives: the resolved invocation (C3); for a strength check also the globs no change touches and the
    /// goal's own files (<see cref="StrengthCheck"/>).
    /// </summary>
    public static byte[] HostArguments(VerifierInvocation invocation, IReadOnlyList<string>? protectedGlobs = null, IReadOnlyList<string>? focus = null, string? skill = null)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("verifier", invocation.Verifier);
            writer.WriteString("kind", invocation.Kind);
            writer.WriteString("program", invocation.Program);
            writer.WriteStartArray("arguments");
            foreach (string argument in invocation.Arguments)
            {
                writer.WriteStringValue(argument);
            }

            writer.WriteEndArray();
            if (invocation.WorkingDirectory is { } directory)
            {
                writer.WriteString("cwd", directory);
            }

            if (StrengthCheck.Is(invocation.Kind))
            {
                StrengthCheck.WriteHostMembers(writer, protectedGlobs ?? [], focus ?? [], skill);
            }

            writer.WriteEndObject();
        }

        return CanonicalJson.Canonicalize(buffer.ToArray());
    }

    public async Task RunAsync(ToolCallBlock call, PreparedToolCall prepared, CancellationToken cancellationToken)
    {
        using JsonDocument document = JsonDocument.Parse(prepared.ArgsCanonical);
        JsonElement arguments = document.RootElement;
        string kind = arguments.GetProperty("kind").GetString()!;
        if (string.Equals(kind, KernelTools.ReviewKind, StringComparison.Ordinal))
        {
            // A review runs no program: the Kernel runs a reviewer in a session of its own (2026-12-10).
            OperationRequest review = Review.ReviewCheck.Request(_scope, call, prepared);
            if (review.Refusal is null && _scope.Record.ActiveGoal is { Phase: GoalPhase.Executing } reviewed)
            {
                // A review begins the goal's verification, as any check does (R6).
                await _scope.Journal.AppendAsync(new GoalVerifying(reviewed.Id)).ConfigureAwait(false);
            }

            await _executor.RunAsync(review, cancellationToken).ConfigureAwait(false);
            return;
        }

        string? verifier = arguments.TryGetProperty("verifier", out JsonElement named) ? named.GetString() : null;
        Planned planned;
        try
        {
            IReadOnlyList<ArtifactId> released = Released(arguments);
            VerifierSet verifiers = await DetectAsync(call.Id, cancellationToken).ConfigureAwait(false);
            planned = Plan(verifiers, verifier, kind, prepared.TimeoutMs, released);
            if (StrengthCheck.Is(kind))
            {
                planned = planned with { Focus = await StrengthCheck.GoalWritesAsync(Record, _scope.Ports.Blobs, cancellationToken).ConfigureAwait(false) };
            }
        }
        catch (ToolException refused)
        {
            await _executor.RunAsync(Refused(prepared, call.Id, refused), cancellationToken).ConfigureAwait(false);
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (_scope.Record.ActiveGoal is { Phase: GoalPhase.Executing } executing)
        {
            // A check begins the goal's verification (R6).
            await _scope.Journal.AppendAsync(new GoalVerifying(executing.Id)).ConfigureAwait(false);
        }

        WorkspaceRevision? before = null;
        var request = new OperationRequest(
            prepared.Entry.Name,
            prepared.Entry,
            call.Id,
            prepared.ArgsCanonical,
            prepared.Entry.Effect,
            _scope.TierFor(prepared.Entry.Effect, prepared.Entry.MinTier),
            prepared.Entry.MutatesWorkspace,
            prepared.TimeoutMs,
            prepared.RuleArguments,
            Target: null,
            () => Describe(planned),
            CommandDigest: planned.Binding.Digest)
        {
            HostArguments = HostArguments(planned.Invocation, planned.Definition.ProtectedGlobs, planned.Focus, StrengthCheck.Is(planned.Definition.Kind) ? StrengthCheck.Skill(_scope.Options.Skills) : null),
            BeforeSend = async stop => before = await RevisionAsync(stop).ConfigureAwait(false),
            Settles = (operation, receipt, streams) => SettleAsync(planned, before, operation, receipt, streams),
        };
        await _executor.RunAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The leases the call cites, each once, every one of them active (R3).</summary>
    private List<ArtifactId> Released(JsonElement arguments)
    {
        if (!arguments.TryGetProperty("release", out JsonElement list))
        {
            return [];
        }

        var released = new List<ArtifactId>();
        foreach (string? given in list.EnumerateArray().Select(static item => item.GetString()))
        {
            if (!ArtifactId.TryParse(given, out ArtifactId id) || Record.Shelf.ActiveLease(id) is null)
            {
                throw new ToolException(ErrorCodes.ToolArgumentsInvalid, $"release names {given}, which is not an artifact leased in this session; nothing was run.");
            }

            if (!released.Contains(id))
            {
                released.Add(id);
            }
        }

        return released;
    }

    /// <summary>The verifiers of the workspace, from one contained read-only <c>verify.detect</c> (C1); a goal's start uses it too.</summary>
    internal async Task<VerifierSet> DetectAsync(string callId, CancellationToken cancellationToken, Func<string, bool>? activated = null)
    {
        var request = new OperationRequest(
            KernelTools.DetectKind,
            KernelTools.DetectEntry,
            callId,
            "{}"u8.ToArray(),
            ToolEffect.Read,
            ContainmentTier.ReadOnly,
            MutatesWorkspace: false,
            KernelTools.DetectEntry.TimeoutMsDefault,
            new Dictionary<string, string>(StringComparer.Ordinal),
            Target: null,
            Describe: static () => []);
        OperationRecord detected = await _executor.RunAsync(request, cancellationToken).ConfigureAwait(false);
        ToolReceipt? receipt = detected.ResultDigest is { } digest ? await ReceiptStore.LoadAsync(_scope.Ports.Blobs, digest, cancellationToken).ConfigureAwait(false) : null;
        if (detected.State != OperationState.Succeeded || receipt is null)
        {
            string why = receipt?.Error?.Message ?? $"it ended {detected.State}";
            throw new ToolException(ErrorCodes.VerifierUnavailable, $"The workspace's verifiers could not be detected: {why}. Nothing was run.");
        }

        // Under a goal, a .ag1s/verify.json verifier is active when the goal pinned it with the owner's approval (R14).
        activated ??= _scope.Record.ActiveGoal is { } goal ? id => goal.Started.Verifiers.Any(pinned => string.Equals(pinned.VerifierId, id, StringComparison.Ordinal)) : null;
        return VerifierSet.Resolve(receipt.Data, _scope.CurrentEnvironment, activated);
    }

    private Planned Plan(VerifierSet verifiers, string? verifier, string kind, int timeoutMs, IReadOnlyList<ArtifactId> released)
    {
        VerifierDefinition definition = verifiers.Find(verifier, kind, out ToolException? refusal) ?? throw refusal!;
        var invocation = new VerifierInvocation(definition.Id, definition.Kind, definition.Program, definition.Arguments, definition.WorkingDirectory);
        InterpreterIdentity? cmd = null;
        if (invocation.ThroughCmd && (cmd = _scope.Environment.FindInterpreter("cmd")) is null)
        {
            throw new ToolException(ErrorCodes.VerifierUnavailable, $"The verifier {definition.Id} runs {definition.Program} through cmd, which is not pinned for this session.");
        }

        // Under a goal a check runs only what the goal pinned, as it pinned it (R7). Its receipt carries the configuration
        // this detection found for what the goal pinned, never the goal's own digest copied: a changed .ag1s/verify.json
        // or ignore rule is then a VerifierConfigDrift at the commit (audit of 2026-12-02, G1).
        Sha256Digest config = verifiers.ConfigDigest();
        if (_scope.Record.ActiveGoal is { } goal)
        {
            PinnedVerifier pinned = goal.Started.Verifiers.FirstOrDefault(one => string.Equals(one.VerifierId, definition.PinnedId, StringComparison.Ordinal))
                ?? throw new ToolException(ErrorCodes.VerifierUnavailable, $"Goal {goal.Id} did not pin the verifier {definition.PinnedId}: it was not active when the goal started, so it is not one of the goal's. Check the verifiers that <goal> lists.");
            if (pinned.DefinitionDigest != definition.Digest)
            {
                throw new ToolException(
                    ErrorCodes.VerifierUnavailable,
                    $"The verifier {definition.PinnedId} has changed since goal {goal.Id} pinned it: its program or its definition is not the one pinned, so it does not run under the goal.");
            }

            config = verifiers.PinnedConfigDigest(goal.Started.Verifiers.Select(static one => one.VerifierId));
        }

        return new Planned(definition, invocation, invocation.Binding(definition.Pinned, cmd, timeoutMs), config, released);
    }

    /// <summary>A check that cannot run: one read-only operation that starts nothing and fails with the refusal (R7).</summary>
    private static OperationRequest Refused(PreparedToolCall prepared, string callId, ToolException refusal) => new(
        KernelTools.CheckRefusedKind,
        prepared.Entry,
        callId,
        prepared.ArgsCanonical,
        ToolEffect.Read,
        ContainmentTier.ReadOnly,
        MutatesWorkspace: false,
        prepared.Entry.TimeoutMsDefault,
        prepared.RuleArguments,
        Target: null,
        Describe: static () => [])
    {
        Refusal = refusal,
    };

    private async Task<WorkspaceRevision> RevisionAsync(CancellationToken cancellationToken) =>
        await _scope.Ports.ToolHost.GetWorkspaceRevisionAsync(Record.SessionId, Record.WorkspaceId, WorkspaceRevisionMode.Content, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// The output artifact and the receipt, after the check's outcome (C4, R5). None when the tool host ran nothing
    /// (its receipt carries no run), or the revision after the run could not be computed: then there is no receipt.
    /// </summary>
    private async Task<IReadOnlyList<EventPayload>> SettleAsync(
        Planned planned, WorkspaceRevision? before, OperationRecord operation, ToolReceipt receipt, IReadOnlyDictionary<string, BlobReference> streams)
    {
        if (before is null || Run.Of(receipt.Data) is not { } run)
        {
            return [];
        }

        bool test = string.Equals(planned.Definition.Kind, "test", StringComparison.Ordinal);
        WorkspaceRevision after;
        BlobReference output;
        string? text = null;
        try
        {
            after = await RevisionAsync(CancellationToken.None).ConfigureAwait(false);
            output = streams.TryGetValue(ToolStreams.Output, out BlobReference sent) ? sent : await ReceiptStore.StoreAsync(_scope.Ports.Blobs, Array.Empty<byte>()).ConfigureAwait(false);
            if (test)
            {
                // A build has no "no tests" rule; a test's output is read for its rule (R4).
                text = Encoding.UTF8.GetString(await ReceiptStore.ReadAsync(_scope.Ports.Blobs, output.Digest, CancellationToken.None).ConfigureAwait(false));
            }
        }
        catch (Exception failed) when (failed is Ag1Exception or IOException)
        {
            return [];
        }

        bool retained = !run.OutputLimit && output.Size == run.OutputBytes && string.Equals(Hex(output.Digest), run.OutputSha256, StringComparison.Ordinal);
        // The definition's own profile, built in or from .ag1s/verify.json, holds its "no tests" rule.
        VerifierProfile profile = planned.Definition.Profile ?? VerifierCatalog.Profiles.First(candidate => string.Equals(candidate.Id, planned.Definition.Id, StringComparison.Ordinal));
        VerificationStatus status = ReceiptStatus.Of(run.TimedOut, retained, run.ExitCode, text is not null && ReceiptStatus.NoTests(profile, text));

        // A strength check's receipt carries what it measured, and passes only when that meets the bar (2026-12-10).
        StrengthResults? strength = StrengthCheck.Is(planned.Definition.Kind) ? StrengthCheck.Results(receipt.Data) : null;
        status = strength is null ? status : StrengthCheck.Status(status, strength);

        // Plan revision 60, B2: a failed test run of a built-in profile with a results format, its output kept whole,
        // certifies its results when that output proves them; any other run certifies nothing.
        TestResults? results = status == VerificationStatus.Failed && retained && text is not null && planned.Definition.CertifiedFormat is { } format
            ? ResultsReader.Read(format, text)
            : null;
        var artifact = new ArtifactRecorded(ArtifactId.New(_scope.Ports.Ids), ArtifactKind.Output, output.Digest, output.Size, KernelTools.Check, operation.Id, Selector: ToolStreams.Output);
        var recorded = new VerificationRecorded(
            VerificationId.New(_scope.Ports.Ids),
            operation.Id,
            planned.Definition.PinnedId,
            KindWords.Of(planned.Definition.Kind),
            planned.ConfigDigest,
            ArgvDigest(planned.Definition.Program, planned.Definition.Arguments),
            run.ExitCode ?? -1,
            status,
            before.Revision,
            after.Revision,
            artifact.ArtifactId,
            // A receipt names its goal, and is a baseline only while no operation of the goal that can change the
            // workspace has started and only when its run began on the goal's starting revision (R8, D11; audit G3).
            Baseline: _scope.Record.ActiveGoal is { Mutated: false } goal && before.Revision == goal.Started.SourceRevision,
            planned.Released,
            _scope.Record.ActiveGoal?.Id,
            results,
            strength);
        return [artifact, recorded];
    }

    /// <summary>What the approver is shown: the verifier, exactly what runs, and the leases its receipt releases.</summary>
    private static IReadOnlyList<ApprovalField> Describe(Planned planned) =>
    [
        new("Verifier", planned.Definition.Id),
        new("Kind", planned.Definition.Kind),
        new("Program", $"{planned.Definition.Pinned.Path} (sha256 {Hex(planned.Definition.Pinned.Sha256)})"),
        new("Interpreter", $"{planned.Binding.Interpreter.Path} (sha256 {Hex(planned.Binding.Interpreter.Sha256)})"),
        new("Command line", planned.Binding.CommandLine),
        new("Working directory", planned.Binding.WorkingDirectory ?? "(workspace root)"),
        new("Time limit", string.Create(CultureInfo.InvariantCulture, $"{planned.Binding.TimeoutMs} ms")),
        new("Leases released", planned.Released.Count == 0 ? "(none)" : string.Join(", ", planned.Released)),
    ];

    private static string Hex(Sha256Digest digest) => Convert.ToHexStringLower(digest.ToArray());

    /// <summary>A resolved check: its definition, what the tool host is sent, the binding, the config digest and the leases.</summary>
    private sealed record Planned(VerifierDefinition Definition, VerifierInvocation Invocation, CommandBinding Binding, Sha256Digest ConfigDigest, IReadOnlyList<ArtifactId> Released)
    {
        /// <summary>For a strength check, the files the goal's own writes changed, which its changes are drawn from; none for any other check.</summary>
        public IReadOnlyList<string> Focus { get; init; } = [];
    }

    /// <summary>How a run ended, as the tool host's receipt says; null for a receipt that carries no run.</summary>
    private sealed record Run(int? ExitCode, bool TimedOut, bool OutputLimit, long OutputBytes, string OutputSha256)
    {
        public static Run? Of(JsonElement data) =>
            data.ValueKind == JsonValueKind.Object
            && data.TryGetProperty("outputSha256", out JsonElement sha) && sha.ValueKind == JsonValueKind.String
            && data.TryGetProperty("outputBytes", out JsonElement bytes) && bytes.ValueKind == JsonValueKind.Number
                ? new Run(
                    data.TryGetProperty("exitCode", out JsonElement exit) && exit.ValueKind == JsonValueKind.Number ? exit.GetInt32() : null,
                    data.TryGetProperty("timedOut", out JsonElement timedOut) && timedOut.ValueKind == JsonValueKind.True,
                    data.TryGetProperty("outputLimit", out JsonElement limit) && limit.ValueKind == JsonValueKind.True,
                    bytes.GetInt64(),
                    sha.GetString()!)
                : null;
    }
}
