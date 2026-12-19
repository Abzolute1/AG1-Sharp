using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Testing;

namespace Ag1.Contracts.Tests.Events;

/// <summary>One populated instance of every event payload, with its expected canonical JSON written by hand.</summary>
internal static class SamplePayloads
{
    private const string Digest1 = "sha256:6b86b273ff34fce19d6b804eff5a3f5747ada4eaa22f1d49c01e52ddb7875b4b";
    private const string Digest2 = "sha256:d4735e3a265e16eee03f59718b9b5d03019c07d8b6c51f90da3a666eec13ab35";
    private const string Op = "opn_00000000000000000000000000000001";
    private const string Apr = "apr_00000000000000000000000000000002";
    private const string Tkt = "tkt_00000000000000000000000000000003";
    private const string Trn = "trn_00000000000000000000000000000005";
    private const string Art = "art_00000000000000000000000000000006";

    private static readonly Sha256Digest D1 = Sha256Digest.Compute("1"u8);
    private static readonly Sha256Digest D2 = Sha256Digest.Compute("2"u8);
    private static readonly OperationId Operation = new(1);
    private static readonly ApprovalId Approval = new(2);
    private static readonly TicketId Ticket = new(3);
    private static readonly TurnId Turn = new(5);
    private static readonly ArtifactId Artifact = new(6);
    private static readonly PolicyRuleData Rule = new("write", [new PolicyPredicateData("path", PredicateKind.Prefix, "docs/")]);
    private const string RuleJson = "{\"predicates\":[{\"argument\":\"path\",\"kind\":\"Prefix\",\"value\":\"docs/\"}],\"tool\":\"write\"}";

    public static IReadOnlyList<(string Type, EventPayload Payload, string Json)> All { get; } =
    [
        (EventTypes.JournalEpochOpened, new EpochOpened(2, 1, 4242, "0.1.0", EpochState.Fenced),
            "{\"epoch\":2,\"hostPid\":4242,\"hostVersion\":\"0.1.0\",\"previousEpoch\":1,\"previousEpochState\":\"Fenced\"}"),
        (EventTypes.JournalEpochClosed, new EpochClosed(2), "{\"epoch\":2}"),
        (EventTypes.JournalRecoveryCompleted, new RecoveryCompleted(2, 3, 1, 2, 4, 5),
            "{\"approvalsVoided\":2,\"epoch\":2,\"operationsInterrupted\":1,\"operationsVoided\":3,\"sessionsSuspended\":5,\"ticketsVoided\":4}"),
        (EventTypes.SessionCreated, new SessionCreated(new WorkspaceId(9), new PolicyRevision(D1)),
            "{\"policyRevision\":\"" + Digest1 + "\",\"workspaceId\":\"wsp_00000000000000000000000000000009\"}"),
        (EventTypes.SessionSuspended, new SessionSuspended(SuspendReason.EpochFenced), "{\"reason\":\"EpochFenced\"}"),
        (EventTypes.SessionResumed, new SessionResumed(), "{}"),
        (EventTypes.SessionClosed, new SessionClosed(), "{}"),
        (EventTypes.SessionWorkspaceMutated, new SessionWorkspaceMutated(Operation), "{\"operationId\":\"" + Op + "\"}"),
        (EventTypes.SessionPolicyChanged, new SessionPolicyChanged(new PolicyRevision(D2)), "{\"policyRevision\":\"" + Digest2 + "\"}"),
        (EventTypes.SessionModeChanged, new SessionModeChanged(SessionMode.FullAccess, Approval), "{\"mode\":\"FullAccess\",\"modeApprovalId\":\"" + Apr + "\"}"),
        (EventTypes.OpProposed, new OpProposed(Operation, "tool", D1, D2),
            "{\"actionDigest\":\"" + Digest2 + "\",\"idempotencyKey\":\"" + Digest1 + "\",\"kind\":\"tool\",\"operationId\":\"" + Op + "\"}"),
        (EventTypes.OpApprovalRequired, new OpApprovalRequired(Operation), "{\"operationId\":\"" + Op + "\"}"),
        (EventTypes.OpAuthorized, new OpAuthorized(Operation, AuthorizationBasis.Approval, Approval),
            "{\"approvalId\":\"" + Apr + "\",\"basis\":\"Approval\",\"operationId\":\"" + Op + "\"}"),
        (EventTypes.OpDenied, new OpDenied(Operation, "policy.deny_rule"), "{\"operationId\":\"" + Op + "\",\"reason\":\"policy.deny_rule\"}"),
        (EventTypes.OpExpired, new OpExpired(Operation), "{\"operationId\":\"" + Op + "\"}"),
        (EventTypes.OpVoided, new OpVoided(Operation, VoidReason.WorkspaceMutated), "{\"operationId\":\"" + Op + "\",\"reason\":\"WorkspaceMutated\"}"),
        (EventTypes.OpStarted, new OpStarted(Operation, Ticket, D1, D2),
            "{\"operationId\":\"" + Op + "\",\"targetBefore\":\"" + Digest1 + "\",\"targetIntended\":\"" + Digest2 + "\",\"ticketId\":\"" + Tkt + "\"}"),
        (EventTypes.OpSucceeded, new OpSucceeded(Operation, D1, EffectCertainty.Committed),
            "{\"effect\":\"Committed\",\"operationId\":\"" + Op + "\",\"resultDigest\":\"" + Digest1 + "\"}"),
        (EventTypes.OpFailed, new OpFailed(Operation, D1, EffectCertainty.None, "AG1-JRN-004"),
            "{\"effect\":\"None\",\"errorCode\":\"AG1-JRN-004\",\"operationId\":\"" + Op + "\",\"resultDigest\":\"" + Digest1 + "\"}"),
        (EventTypes.OpCancelled, new OpCancelled(Operation, EffectCertainty.Unknown), "{\"effect\":\"Unknown\",\"operationId\":\"" + Op + "\"}"),
        (EventTypes.OpInterrupted, new OpInterrupted(Operation, EffectCertainty.Unknown), "{\"effect\":\"Unknown\",\"operationId\":\"" + Op + "\"}"),
        (EventTypes.OpEffectResolved, new OpEffectResolved(Operation, EffectCertainty.None, D1),
            "{\"effect\":\"None\",\"observedDigest\":\"" + Digest1 + "\",\"operationId\":\"" + Op + "\"}"),
        (EventTypes.ApprovalRequested, new ApprovalRequested(Approval, Operation, D1, 7, new PolicyRevision(D2)),
            "{\"actionDigest\":\"" + Digest1 + "\",\"approvalId\":\"" + Apr + "\",\"operationId\":\"" + Op + "\",\"policyRevision\":\"" + Digest2 + "\",\"workspaceMutationSeq\":7}"),
        (EventTypes.ApprovalGranted, new ApprovalGranted(Approval), "{\"approvalId\":\"" + Apr + "\"}"),
        (EventTypes.ApprovalDenied, new ApprovalDenied(Approval), "{\"approvalId\":\"" + Apr + "\"}"),
        (EventTypes.ApprovalExpired, new ApprovalExpired(Approval), "{\"approvalId\":\"" + Apr + "\"}"),
        (EventTypes.ApprovalVoided, new ApprovalVoided(Approval, VoidReason.PolicyChanged), "{\"approvalId\":\"" + Apr + "\",\"reason\":\"PolicyChanged\"}"),
        (EventTypes.ApprovalConsumed, new ApprovalConsumed(Approval, Operation, D1),
            "{\"actionDigest\":\"" + Digest1 + "\",\"approvalId\":\"" + Apr + "\",\"operationId\":\"" + Op + "\"}"),
        (EventTypes.ApprovalControlRequested, new ApprovalControlRequested(Approval, "policy.set", D1, new PolicyRevision(D2)),
            "{\"actionDigest\":\"" + Digest1 + "\",\"approvalId\":\"" + Apr + "\",\"policyRevision\":\"" + Digest2 + "\",\"subject\":\"policy.set\"}"),
        (EventTypes.ApprovalControlConsumed, new ApprovalControlConsumed(Approval, D1),
            "{\"actionDigest\":\"" + Digest1 + "\",\"approvalId\":\"" + Apr + "\"}"),
        (EventTypes.TicketIssued, new TicketIssued(Ticket, Operation, D1, TestClock.Start.AddSeconds(30)),
            "{\"actionDigest\":\"" + Digest1 + "\",\"expiresUtc\":\"2026-01-01T00:00:30.0000000Z\",\"operationId\":\"" + Op + "\",\"ticketId\":\"" + Tkt + "\"}"),
        (EventTypes.TicketConsumed, new TicketConsumed(Ticket, Operation, D1),
            "{\"actionDigest\":\"" + Digest1 + "\",\"operationId\":\"" + Op + "\",\"ticketId\":\"" + Tkt + "\"}"),
        (EventTypes.TicketVoided, new TicketVoided(Ticket, VoidReason.EpochFenced), "{\"reason\":\"EpochFenced\",\"ticketId\":\"" + Tkt + "\"}"),
        (EventTypes.WorkspaceGranted,
            new WorkspaceGranted(
                @"C:\ws",
                "00000000deadbeef",
                "000000000000000000000000000000ab",
                "S-1-15-3-1024-1",
                "S-1-15-3-1024-2",
                "ag1s.ws.00000000000000000000000000000009",
                "O:BAG:BAD:(A;;FA;;;BA)"),
            "{\"fileId\":\"000000000000000000000000000000ab\",\"preGrantSddl\":\"O:BAG:BAD:(A;;FA;;;BA)\","
            + "\"profileName\":\"ag1s.ws.00000000000000000000000000000009\",\"readSid\":\"S-1-15-3-1024-1\",\"rootPath\":\"C:\\\\ws\","
            + "\"volumeSerial\":\"00000000deadbeef\",\"writeSid\":\"S-1-15-3-1024-2\"}"),
        (EventTypes.WorkspaceRevoked, new WorkspaceRevoked(), "{}"),
        (EventTypes.SecretSet, new SecretSet("provider", "anthropic", "a1b2c3d4"), """{"fingerprint":"a1b2c3d4","kind":"provider","name":"anthropic"}"""),
        (EventTypes.SecretDeleted, new SecretDeleted("provider", "anthropic"), """{"kind":"provider","name":"anthropic"}"""),
        (EventTypes.ToolchainGranted, new ToolchainGranted(@"C:\tools", "S-1-15-3-1024-3", "D:(A;;FA;;;BA)"),
            "{\"capabilitySid\":\"S-1-15-3-1024-3\",\"path\":\"C:\\\\tools\",\"preGrantSddl\":\"D:(A;;FA;;;BA)\"}"),
        (EventTypes.ToolchainRevoked, new ToolchainRevoked(@"C:\tools"), "{\"path\":\"C:\\\\tools\"}"),
        (EventTypes.ContainmentLaunched,
            new ContainmentLaunched(
                new SessionId(4),
                1234,
                ContainmentTier.Write,
                ["S-1-15-3-1", "S-1-15-3-2"],
                JobLimits.For(new ResourceCaps(1024, 8)),
                @"C:\Windows\System32\cmd.exe",
                D1),
            "{\"capabilitySids\":[\"S-1-15-3-1\",\"S-1-15-3-2\"],\"executablePath\":\"C:\\\\Windows\\\\System32\\\\cmd.exe\","
            + "\"executableSha256\":\"" + Digest1 + "\",\"jobLimits\":{\"activeProcesses\":8,\"cpuRate\":9500,\"cpuRateFlags\":5,"
            + "\"jobMemoryBytes\":1024,\"limitFlags\":9736,\"uiRestrictions\":255},\"pid\":1234,"
            + "\"sessionId\":\"ses_00000000000000000000000000000004\",\"tier\":\"Write\"}"),
        (EventTypes.ContainmentExited, new ContainmentExited(1234, 0, TimedOut: false, 4096, 3),
            "{\"exitCode\":0,\"peakJobMemoryBytes\":4096,\"pid\":1234,\"timedOut\":false,\"totalProcesses\":3}"),
        (EventTypes.TurnStarted, new TurnStarted(Turn, D1, 12, D2, new PolicyRevision(D1)),
            "{\"policyRevision\":\"" + Digest1 + "\",\"prompt\":\"" + Digest1 + "\",\"promptBytes\":12,\"toolSurface\":\"" + Digest2 + "\",\"turnId\":\"" + Trn + "\"}"),
        (EventTypes.ContextCompiled, new ContextCompiled(Turn, 1, D1, new ContextStats(3, 100, 200, 30, 110)),
            "{\"request\":1,\"requestDigest\":\"" + Digest1 + "\",\"stats\":{\"estimatedTokens\":110,\"headBytes\":100,\"historyBytes\":200,\"messages\":3,\"tailBytes\":30},\"turnId\":\"" + Trn + "\"}"),
        (EventTypes.TurnModelRequested, new TurnModelRequested(Turn, 1, D1),
            "{\"request\":1,\"requestDigest\":\"" + Digest1 + "\",\"turnId\":\"" + Trn + "\"}"),
        (EventTypes.TurnModelResponded, new TurnModelResponded(Turn, 1, D2, 512, 120, 14, StopReason.ToolUse),
            "{\"inputTokens\":120,\"outputTokens\":14,\"request\":1,\"response\":\"" + Digest2 + "\",\"responseBytes\":512,\"stop\":\"ToolUse\",\"turnId\":\"" + Trn + "\"}"),
        (EventTypes.TurnRetryScheduled, new TurnRetryScheduled(Turn, 1, 2, 741, ErrorClass.Transient, "AG1-PRV-017"),
            "{\"attempt\":2,\"class\":\"Transient\",\"code\":\"AG1-PRV-017\",\"delayMs\":741,\"request\":1,\"turnId\":\"" + Trn + "\"}"),
        (EventTypes.TurnResponseDiscarded, new TurnResponseDiscarded(Turn, 1, 1, D2, 96),
            "{\"attempt\":1,\"request\":1,\"response\":\"" + Digest2 + "\",\"responseBytes\":96,\"turnId\":\"" + Trn + "\"}"),
        (EventTypes.ContextCalibrated, new ContextCalibrated(Turn, 2, 12_345),
            "{\"factorTenThousandths\":12345,\"request\":2,\"turnId\":\"" + Trn + "\"}"),
        (EventTypes.ContextCalibrationSeeded, new ContextCalibrationSeeded(Turn, 130, 100),
            "{\"estimatedTokens\":100,\"exactTokens\":130,\"turnId\":\"" + Trn + "\"}"),
        (EventTypes.TurnEnded, new TurnEnded(Turn, TurnOutcome.EndTurn), "{\"outcome\":\"EndTurn\",\"turnId\":\"" + Trn + "\"}"),
        (EventTypes.SessionTainted, new SessionTainted("file:outside-workspace", Operation),
            "{\"operationId\":\"" + Op + "\",\"source\":\"file:outside-workspace\"}"),
        (EventTypes.PolicyRuleAdded, new PolicyRuleAdded(Rule, new PolicyRevision(D1)), "{\"revision\":\"" + Digest1 + "\",\"rule\":" + RuleJson + "}"),
        (EventTypes.PolicyRuleRemoved, new PolicyRuleRemoved(Rule, new PolicyRevision(D2)), "{\"revision\":\"" + Digest2 + "\",\"rule\":" + RuleJson + "}"),
        (EventTypes.PolicyModeChanged, new PolicyModeChanged(SessionMode.Autonomous, new PolicyRevision(D2)),
            "{\"mode\":\"Autonomous\",\"revision\":\"" + Digest2 + "\"}"),
        (EventTypes.PolicyHelloChanged, new PolicyHelloChanged(true, new PolicyRevision(D2)), "{\"required\":true,\"revision\":\"" + Digest2 + "\"}"),
        (EventTypes.McpServerRegistered, new McpServerRegistered("fixture", "{\"name\":\"fixture\"}", D1), "{\"definition\":\"{\\\"name\\\":\\\"fixture\\\"}\",\"identityDigest\":\"" + Digest1 + "\",\"name\":\"fixture\"}"),
        (EventTypes.McpServerDrifted, new McpServerDrifted("fixture", D1, D2), "{\"actualSha256\":\"" + Digest2 + "\",\"expectedSha256\":\"" + Digest1 + "\",\"name\":\"fixture\"}"),
        (EventTypes.McpToolApproved, new McpToolApproved("fixture", "echo", D1, "ask", "read"), "{\"effect\":\"read\",\"metadataDigest\":\"" + Digest1 + "\",\"permission\":\"ask\",\"server\":\"fixture\",\"tool\":\"echo\"}"),
        (EventTypes.McpToolDrifted, new McpToolDrifted("fixture", "echo", D1, D2), "{\"approvedDigest\":\"" + Digest1 + "\",\"listedDigest\":\"" + Digest2 + "\",\"server\":\"fixture\",\"tool\":\"echo\"}"),
        (EventTypes.ModelUsageRecorded, new ModelUsageRecorded(Turn, 1, "anthropic", "claude-opus-5-5", "2026-12-03", 100, 2_000, 50, 0, 300, 120, "USD", new Ag1.Domain.Providers.Pricing.TokenRates(4_000_000, 20_000_000, 200_000, 5_000_000, 8_000_000), 7_050_000_000, AtMost: false),
            "{\"atMost\":false,\"cacheRead\":2000,\"cacheWrite\":50,\"cacheWriteLong\":0,\"costPicos\":7050000000,\"currency\":\"USD\",\"day\":\"2026-12-03\",\"free\":false,\"freshInput\":100,\"model\":\"claude-opus-5-5\",\"output\":300,\"provider\":\"anthropic\",\"rates\":{\"cacheRead\":200000,\"cacheWrite\":5000000,\"cacheWriteLong\":8000000,\"input\":4000000,\"output\":20000000},\"reasoning\":120,\"request\":1,\"turnId\":\"" + Trn + "\"}"),
        (EventTypes.McpCalled, new McpCalled(Operation, "fixture", "echo", D1, D2, D1, D2, false),
            "{\"argumentsSha256\":\"" + Digest1 + "\",\"identityDigest\":\"" + Digest1 + "\",\"isError\":false,\"metadataDigest\":\"" + Digest2 + "\",\"operationId\":\"" + Op + "\",\"responseSha256\":\"" + Digest2 + "\",\"server\":\"fixture\",\"tool\":\"echo\"}"),
        (EventTypes.ArtifactRecorded, new ArtifactRecorded(Artifact, ArtifactKind.Result, D2, 4096, "read", Operation, MessageSeq: 4, FileReference: "file:src/a.cs@sha256:" + Digest1[7..], Lines: "1-40"),
            "{\"artifactId\":\"" + Art + "\",\"bytes\":4096,\"fileReference\":\"file:src/a.cs@sha256:" + Digest1[7..] + "\",\"kind\":\"Result\",\"lines\":\"1-40\",\"messageSeq\":4,\"operationId\":\"" + Op + "\",\"sha256\":\"" + Digest2 + "\",\"tool\":\"read\"}"),
        (EventTypes.ContextRecorded, new ContextRecorded(Turn, [new RecordedMessage(3, D1, 120), new RecordedMessage(4, D2, 4400)]),
            "{\"messages\":[{\"bytes\":120,\"digest\":\"" + Digest1 + "\",\"messageSeq\":3},{\"bytes\":4400,\"digest\":\"" + Digest2 + "\",\"messageSeq\":4}],\"turnId\":\"" + Trn + "\"}"),
        (EventTypes.ContextMigrated, new ContextMigrated(Turn, 12), "{\"requests\":12,\"turnId\":\"" + Trn + "\"}"),
        (EventTypes.ContextReduced, new ContextReduced(Turn, 2, [new ReducedMessage(4, Rung.ResultStub, D1, Artifact), new ReducedMessage(7, Rung.RoundPruned)]),
            "{\"entries\":[{\"artifactId\":\"" + Art + "\",\"messageSeq\":4,\"rung\":\"ResultStub\",\"stubDigest\":\"" + Digest1 + "\"},{\"messageSeq\":7,\"rung\":\"RoundPruned\"}],\"request\":2,\"turnId\":\"" + Trn + "\"}"),
        (EventTypes.ContextRebased, new ContextRebased(Turn, 2, RebaseReason.Resumed, 3, 9000, 4100, D2),
            "{\"firstChangedIndex\":3,\"key\":\"" + Digest2 + "\",\"reason\":\"Resumed\",\"request\":2,\"tokensAfter\":4100,\"tokensBefore\":9000,\"turnId\":\"" + Trn + "\"}"),
        (EventTypes.EgressRequested, new EgressRequested(Operation, 1, "POST", "https://example.com", D1, 12, D2),
            "{\"bodyBytes\":12,\"bodySha256\":\"" + Digest2 + "\",\"method\":\"POST\",\"operationId\":\"" + Op + "\",\"origin\":\"https://example.com\",\"requestSeq\":1,\"urlSha256\":\"" + Digest1 + "\"}"),
        (EventTypes.EgressDenied, new EgressDenied(Operation, 1, "EgressPrivateAddress", "10.0.0.1"),
            "{\"address\":\"10.0.0.1\",\"operationId\":\"" + Op + "\",\"reason\":\"EgressPrivateAddress\",\"requestSeq\":1}"),
        (EventTypes.EgressCompleted, new EgressCompleted(Operation, 1, 200, "203.0.113.7", D2, 4096, Truncated: false),
            "{\"operationId\":\"" + Op + "\",\"remoteAddress\":\"203.0.113.7\",\"requestSeq\":1,\"responseBytes\":4096,\"responseSha256\":\"" + Digest2 + "\",\"status\":200,\"truncated\":false}"),
        (EventTypes.EgressFailed, new EgressFailed(Operation, 1, "AG1-EGR-009"),
            "{\"errorCode\":\"AG1-EGR-009\",\"operationId\":\"" + Op + "\",\"requestSeq\":1}"),
        (EventTypes.PolicyEgressAdded, new PolicyEgressAdded(new PolicyEgressData("*.example.com", 443, "https"), new PolicyRevision(D1)),
            "{\"entry\":{\"host\":\"*.example.com\",\"port\":443,\"scheme\":\"https\"},\"revision\":\"" + Digest1 + "\"}"),
        (EventTypes.PolicyEgressRemoved, new PolicyEgressRemoved(new PolicyEgressData("example.com", 443, "https"), new PolicyRevision(D2)),
            "{\"entry\":{\"host\":\"example.com\",\"port\":443,\"scheme\":\"https\"},\"revision\":\"" + Digest2 + "\"}"),
        .. SchemaSixSamples.All,
        .. SkillSamples.All,
        (EventTypes.SessionImageCreated, new SessionImageCreated(Turn, D1, D2, 512, 768, Edited: true),
            "{\"edited\":true,\"height\":768,\"image\":\"" + Digest2 + "\",\"prompt\":\"" + Digest1 + "\",\"turnId\":\"" + Trn + "\",\"width\":512}"),
    ];
}
