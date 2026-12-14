using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Verification;

namespace Ag1.Kernel.Goals;

/// <summary>
/// Starts a goal inside the turn whose prompt is its statement, before the model is first asked (plan revision 43,
/// G2): the verifiers are detected and resolved as a check resolves them; the <c>content</c> revision is taken; the
/// baseline manifest of the pinned verifiers' protected globs is stored; and <c>goal.started</c> pins it all.
/// </summary>
internal sealed class GoalStarter
{
    private readonly ExecutionScope _scope;
    private readonly OperationExecutor _executor;

    public GoalStarter(ExecutionScope scope, OperationExecutor executor)
    {
        _scope = scope;
        _executor = executor;
    }

    /// <summary>
    /// The canonical JSON of a baseline, <c>{globs, files: [{path, sha256}]}</c>: the globs it was taken over, sorted, and
    /// the files in the order the tool host listed them (plan revision 46, R4).
    /// </summary>
    public static byte[] ManifestJson(IReadOnlyList<string> globs, WorkspaceManifest manifest)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("globs");
            foreach (string glob in globs)
            {
                writer.WriteStringValue(glob);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("files");
            foreach (ManifestEntry file in manifest.Files)
            {
                writer.WriteStartObject();
                writer.WriteString("path", file.Path);
                writer.WriteString("sha256", file.Sha256);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return CanonicalJson.Canonicalize(buffer.ToArray());
    }

    /// <summary>
    /// The file's verifiers: their programs pinned inside the toolchain grants (R11), each asked of the owner (R12), those granted added to
    /// <paramref name="pinned"/> with their approvals.
    /// </summary>
    /// <exception cref="ToolException">The file defines verifiers and nobody attends the session to be asked about them (2026-12-12).</exception>
    private async Task ActivateAsync(CheckCalls checks, VerifierSet verifiers, List<VerifierDefinition> pinned, List<ControlConsumption> approvals, CancellationToken cancellationToken)
    {
        // The file's verifiers: their programs pinned inside the toolchain grants (R11), each asked of the owner (R12).
        _scope.AddPrograms(await _scope.Ports.ToolHost.PinProgramsAsync(_scope.Record.SessionId, _scope.Record.WorkspaceId, verifiers.AwaitingPrograms, cancellationToken).ConfigureAwait(false));
        VerifierSet candidates = await checks.DetectAsync("goal", cancellationToken, static _ => true).ConfigureAwait(false);
        VerifierDefinition[] offered = [.. candidates.Definitions.Where(static definition => definition.FromFile)];
        if (offered.Length > 0 && _scope.Ports.Decisions?.Attended != true)
        {
            // Fail closed (2026-12-12): the owner's own acceptance checks were left out unseen when nobody attended the session to be
            // asked about them, and the goal ran without them. An owner who is asked and declines leaves them out, as before.
            throw new ToolException(
                ErrorCodes.VerifierFileInvalid,
                $"The goal did not start: .ag1s/verify.json defines {string.Join(", ", offered.Select(static definition => definition.PinnedId))}, which run only once the owner approves them, and nobody attends this session to be asked. Start the goal again with the session open in the desktop app or in a terminal that answers for the owner, or remove .ag1s/verify.json to start it without them.");
        }

        foreach (VerifierDefinition file in offered)
        {
            if (_scope.Ports.Decisions is { } decisions
                && await decisions.AskActivationAsync(_scope.Record.SessionId, _scope.Record.PolicyRevision, file.PinnedId, file.Digest, Fields(file, candidates.FileDigest), cancellationToken).ConfigureAwait(false) is { } granted)
            {
                approvals.Add(granted);
                pinned.Add(file);
            }
        }
    }

    /// <summary>
    /// Starts the goal of <paramref name="spec"/> and returns its <c>goal.started</c>; <paramref name="read"/> are its specification files
    /// when the turn read them already, to measure the goal for <see cref="PlanOffer"/>.
    /// </summary>
    /// <exception cref="Ag1Exception">The goal cannot start: the code says why (R3).</exception>
    public async Task<GoalStarted> StartAsync(GoalSpec spec, CancellationToken cancellationToken, IReadOnlyList<GoalSpecFile>? read = null)
    {
        var checks = new CheckCalls(_scope, _executor);
        VerifierSet verifiers = await checks.DetectAsync("goal", cancellationToken).ConfigureAwait(false);
        if (verifiers.FileProblem is { } invalid)
        {
            throw new ToolException(ErrorCodes.VerifierFileInvalid, $"{invalid}. The goal did not start; fix or remove the file and start it again.");
        }

        IToolHostClient host = _scope.Ports.ToolHost;
        // A rigorous goal pins each active profile's strength check too (2026-12-10); an ordinary goal pins exactly what it did before.
        List<VerifierDefinition> pinnedDefinitions = [.. verifiers.PinnedBy(spec.Rigorous)];
        List<ControlConsumption> approvals = [];
        if (verifiers.AwaitingPrograms.Count > 0)
        {
            await ActivateAsync(checks, verifiers, pinnedDefinitions, approvals, cancellationToken).ConfigureAwait(false);
        }

        string[] proofWithoutVerifier = [.. spec.RequiredProofs
            .Where(requirement => !pinnedDefinitions.Any(definition => string.Equals(definition.PinnedId, requirement.VerifierId, StringComparison.Ordinal)))
            .Select(static requirement => requirement.Id)
            .Order(StringComparer.Ordinal)];
        if (proofWithoutVerifier.Length > 0)
        {
            throw new ToolException(
                ErrorCodes.VerifierFileInvalid,
                $"The goal did not start: non-negotiable requirement(s) {string.Join(", ", proofWithoutVerifier)} name a verifier that is not pinned for this goal. Add an approved verifier that proves each requirement, or remove the requirement.");
        }

        // The specification's files as they are now, each read for its first line (2026-12-10).
        IReadOnlyList<GoalSpecFile> specs = read ?? (spec.SpecFiles.Count == 0 ? [] : await new SpecFiles(_scope, _executor).RecordAsync(spec.SpecFiles, cancellationToken).ConfigureAwait(false));
        WorkspaceRevision revision = await host.GetWorkspaceRevisionAsync(_scope.Record.SessionId, _scope.Record.WorkspaceId, WorkspaceRevisionMode.Content, cancellationToken).ConfigureAwait(false);
        string[] globs = ProtectedGlobs(pinnedDefinitions);
        WorkspaceManifest manifest = globs.Length == 0
            ? new WorkspaceManifest([], 0)
            : await host.GetWorkspaceManifestAsync(_scope.Record.SessionId, _scope.Record.WorkspaceId, globs, cancellationToken).ConfigureAwait(false);
        BlobReference baseline = await ReceiptStore.StoreAsync(_scope.Ports.Blobs, ManifestJson(globs, manifest)).ConfigureAwait(false);

        var started = new GoalStarted(
            GoalId.New(_scope.Ports.Ids),
            spec.Objective,
            spec.Criteria,
            spec.Mode,
            spec.AllowTestChanges,
            spec.EffectiveBudgets,
            VerifierSet.ConfigDigestOf(pinnedDefinitions, verifiers.FileDigest, verifiers.IgnoreRules),
            [.. pinnedDefinitions.Select(static definition => new PinnedVerifier(
                definition.PinnedId,
                definition.Id,
                KindWords.Of(definition.Kind),
                definition.Digest)),

                // A rigorous goal pins the independent review of its work too, the one verifier of its kind, last (2026-12-10).
                .. spec.Rigorous ? [Review.ReviewCheck.Pinned] : Array.Empty<PinnedVerifier>()],
            baseline.Digest,
            revision.Revision,
            spec.RequiredProofs,
            spec.Rigorous ? true : null,
            specs.Count == 0 ? null : specs,
            spec.PlanByRule ? true : null);
        // Each approval is spent in the batch of the goal's start that pins its verifier, which pays for it (R13; D9). A goal longer than
        // its section shows keeps its whole statement as an artifact of the session, recorded with it (row D-P8-119).
        EventPayload[] whole = GoalText.Shortened(started) ? [await WholeAsync(spec, started.GoalId).ConfigureAwait(false)] : [];
        await _scope.Journal.AppendAsync([.. approvals.Select(static approval => new ApprovalControlConsumed(approval.ApprovalId, approval.ActionDigest)), started, .. whole]).ConfigureAwait(false);
        return started;
    }

    /// <summary>
    /// The artifact of the whole statement of goal <paramref name="goal"/>, its bytes stored: a payload of this turn, at the message that is
    /// its prompt (row D-P8-119).
    /// </summary>
    private async Task<ArtifactRecorded> WholeAsync(GoalSpec spec, GoalId goal)
    {
        BlobReference stored = await ReceiptStore.StoreAsync(_scope.Ports.Blobs, System.Text.Encoding.UTF8.GetBytes(spec.Statement())).ConfigureAwait(false);
        IReadOnlyList<RecordedMessage> messages = _scope.Record.Messages;
        return GoalText.Record(ArtifactId.New(_scope.Ports.Ids), stored, goal, _scope.TurnId, messages.Count > 0 ? messages[^1].MessageSeq : 1);
    }

    /// <summary>
    /// The globs a goal's baseline is taken over: every pinned verifier's, and <see cref="AlwaysProtected"/> whatever is
    /// pinned (audit G1), sorted and each once.
    /// </summary>
    public static string[] ProtectedGlobs(IEnumerable<VerifierDefinition> pinned) =>
        [.. pinned.SelectMany(static definition => definition.ProtectedGlobs).Append(AlwaysProtected).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>
    /// The harness's own configuration in the workspace, <c>.ag1s/**</c>: the verifiers, the ignore rules. It decides what
    /// verifies the goal and what its revisions count, so every goal protects it.
    /// </summary>
    public const string AlwaysProtected = ".ag1s/**";

    /// <summary>What the owner is shown about a verifier the file defines (R12): it, its program, what it runs, what it protects, the file.</summary>
    private static IReadOnlyList<ApprovalField> Fields(VerifierDefinition file, Sha256Digest? fileDigest) =>
    [
        new("Verifier", file.PinnedId),
        new("Kind", file.Kind),
        new("Program", $"{file.Pinned.Path} (sha256 {Convert.ToHexStringLower(file.Pinned.Sha256.ToArray())})"),
        new("Arguments", file.Arguments.Count == 0 ? "(none)" : string.Join(" ", file.Arguments.Select(static argument => "\"" + argument + "\""))),
        new("Protected globs", file.ProtectedGlobs.Count == 0 ? "(none)" : string.Join(", ", file.ProtectedGlobs)),
        new("Defined by", ".ag1s/verify.json" + (fileDigest is { } digest ? " " + digest : string.Empty)),
    ];
}
