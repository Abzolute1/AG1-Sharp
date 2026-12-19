using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Testing;

namespace Ag1.Contracts.Tests.Events;

public sealed class EventRegistryTests
{
    public static TheoryData<string> SampleTypes => [.. SamplePayloads.All.Select(static s => s.Type)];

    [Fact]
    public void A_goals_optional_limits_and_need_are_written_only_when_present_and_a_limit_never_carries_its_derived_words()
    {
        // Row D-P8-115: a resume may carry new limits, a pause at a limit what the next request needed; neither is written when absent,
        // and a budget's "is it limited" words are never part of the record.
        var goal = new GoalId(10);
        var limits = new GoalBudgets(GoalBudgets.NoLimit, 3_600_000, 50, GoalBudgets.NoLimitCount);
        string resumed = Encoding.UTF8.GetString(EventRegistry.Encode(new GoalResumed(goal, limits)));
        string stalled = Encoding.UTF8.GetString(EventRegistry.Encode(new GoalStalled(goal, StallReason.BudgetExhausted, 4_096)));

        Assert.Equal("{\"budgets\":{\"modelRequests\":2147483647,\"tokens\":9223372036854775807,\"toolCalls\":50,\"wallClockMs\":3600000},\"goalId\":\"" + goal + "\"}", resumed);
        Assert.Contains("\"needed\":4096", stalled, StringComparison.Ordinal);
        Assert.DoesNotContain("needed", Encoding.UTF8.GetString(EventRegistry.Encode(new GoalStalled(goal, StallReason.NoProgress))), StringComparison.Ordinal);
        Assert.Equal(new GoalResumed(goal, limits), EventRegistry.Decode(EventTypes.GoalResumed, 1, Encoding.UTF8.GetBytes(resumed)));
        Assert.Equal(new GoalStalled(goal, StallReason.BudgetExhausted, 4_096), EventRegistry.Decode(EventTypes.GoalStalled, 1, Encoding.UTF8.GetBytes(stalled)));
        Assert.Equal((false, true, true, false, true), (limits.LimitsTokens, limits.LimitsTime, limits.LimitsToolCalls, limits.LimitsRequests, limits.AnyUnlimited));
    }

    [Fact]
    public void Every_registered_type_has_a_sample()
    {
        Assert.Equal(
            EventRegistry.All.Select(static d => d.Type).Order(StringComparer.Ordinal),
            SamplePayloads.All.Select(static s => s.Type).Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
    }

    [Theory]
    [MemberData(nameof(SampleTypes))]
    public void Payload_encodes_to_the_expected_canonical_json(string type)
    {
        (_, EventPayload payload, string json) = Sample(type);

        byte[] encoded = EventRegistry.Encode(payload);

        Assert.Equal(json, Encoding.UTF8.GetString(encoded));
        Assert.True(CanonicalJson.IsCanonical(encoded));
        Assert.Equal(type, EventRegistry.DescriptorOf(payload).Type);
        Assert.True(EventRegistry.TryFind(type, out EventDescriptor? descriptor));
        Assert.Equal(payload.GetType(), descriptor.PayloadType);
    }

    [Theory]
    [MemberData(nameof(SampleTypes))]
    public void Payload_round_trips(string type)
    {
        (_, EventPayload payload, string json) = Sample(type);

        EventPayload decoded = EventRegistry.Decode(type, 1, Encoding.UTF8.GetBytes(json));

        Assert.Equal(payload, decoded);
        Assert.Equal(json, Encoding.UTF8.GetString(EventRegistry.Encode(decoded)));
    }

    [Theory]
    [MemberData(nameof(SampleTypes))]
    public void An_event_built_from_a_payload_is_accepted_back(string type)
    {
        (_, EventPayload payload, _) = Sample(type);

        NewEvent created = EventRegistry.CreateEvent(new EventId(77), payload);

        Assert.Equal(new EventId(77), created.Id);
        Assert.Equal(type, created.Type);
        Assert.Equal(1, created.SchemaVersion);
        Assert.Null(created.CausationId);
        Assert.Null(created.CorrelationId);
        Assert.Equal(payload, EventRegistry.Decode(created.Type, created.SchemaVersion, created.Payload.Span));
    }

    [Theory]
    [MemberData(nameof(SampleTypes))]
    public void An_unknown_member_is_rejected(string type)
    {
        (_, _, string json) = Sample(type);
        string withExtra = string.Equals(json, "{}", StringComparison.Ordinal) ? "{\"zzz\":1}" : json[..^1] + ",\"zzz\":1}";

        JournalException error = Assert.Throws<JournalException>(() => EventRegistry.Decode(type, 1, Encoding.UTF8.GetBytes(withExtra)));

        Assert.Equal(ErrorCodes.PayloadInvalid, error.Code);
    }

    [Fact]
    public void Optional_members_are_absent_rather_than_null()
    {
        Assert.Equal("{\"basis\":\"Policy\",\"operationId\":\"opn_00000000000000000000000000000001\"}", Json(new OpAuthorized(new OperationId(1), AuthorizationBasis.Policy)));
        Assert.Equal("{}", Json(new SessionWorkspaceMutated()));
        Assert.Equal(
            "{\"operationId\":\"opn_00000000000000000000000000000001\",\"ticketId\":\"tkt_00000000000000000000000000000002\"}",
            Json(new OpStarted(new OperationId(1), new TicketId(2))));
        Assert.Equal(
            "{\"epoch\":1,\"hostPid\":1,\"hostVersion\":\"v\",\"previousEpoch\":0}",
            Json(new EpochOpened(1, 0, 1, "v")));

        JournalException error = Assert.Throws<JournalException>(() =>
            EventRegistry.Decode(EventTypes.SessionWorkspaceMutated, 1, "{\"operationId\":null}"u8));
        Assert.Equal(ErrorCodes.PayloadNotCanonical, error.Code);
    }

    [Fact]
    public void A_compiled_request_written_before_schema_four_reads_back_without_a_report_and_one_with_a_report_and_its_parts_keeps_them()
    {
        const string Old = "{\"request\":1,\"requestDigest\":\"sha256:6b86b273ff34fce19d6b804eff5a3f5747ada4eaa22f1d49c01e52ddb7875b4b\",\"stats\":{\"estimatedTokens\":110,\"headBytes\":100,\"historyBytes\":200,\"messages\":3,\"tailBytes\":30},\"turnId\":\"trn_00000000000000000000000000000005\"}";
        var compiled = (ContextCompiled)EventRegistry.Decode(EventTypes.ContextCompiled, 1, Encoding.UTF8.GetBytes(Old));
        Assert.Null(compiled.Compile);
        Assert.Equal(Old, Json(compiled));

        var report = new CompileReport(Sha256Digest.Compute("k"u8), 900, 400, 620, 483, 120, 4, 30, 55, 100, 0, 7, Rebase: true, new RungCounts(5, 1, 2, 3, 2, 4, 0));
        var parts = new RequestParts(Sha256Digest.Compute("s"u8), Sha256Digest.Compute("t"u8), Sha256Digest.Compute("l"u8), 8192, Ag1.Contracts.Model.ModelEffort.Medium, [new MarkerRecord(MarkerKind.Catalog, 4, Sha256Digest.Compute("m"u8), "3:8123")]);
        ContextCompiled reported = compiled with { Compile = report, Parts = parts };
        string json = Json(reported);
        Assert.Contains("\"parts\":{\"effort\":\"Medium\",\"markers\":[{\"beforeSeq\":4,\"digest\":\"sha256:", json, StringComparison.Ordinal);
        Assert.Contains("\"kind\":\"Catalog\",\"state\":\"3:8123\"}],\"maxOutputTokens\":8192,\"system\":\"sha256:", json, StringComparison.Ordinal);

        Assert.Contains(
            "\"compile\":{\"atRung\":{\"metadataEvicted\":3,\"payloadStub\":1,\"resultStub\":5,\"roundPruned\":2,\"segmentArchived\":4,\"summarised\":0,\"thinkingDropped\":2},\"fixedTokens\":120,\"headroom\":100,\"key\":\"sha256:",
            json,
            StringComparison.Ordinal);
        Assert.Equal(reported, EventRegistry.Decode(EventTypes.ContextCompiled, 1, Encoding.UTF8.GetBytes(json)));
    }

    [Theory]
    [InlineData("{\"entries\":[{\"messageSeq\":4,\"rung\":\"resultStub\"}],\"request\":2,\"turnId\":\"trn_00000000000000000000000000000005\"}")]
    [InlineData("{\"entries\":[{\"messageSeq\":4,\"rung\":1}],\"request\":2,\"turnId\":\"trn_00000000000000000000000000000005\"}")]
    [InlineData("{\"entries\":[{\"messageSeq\":4,\"rung\":\"Evaporated\"}],\"request\":2,\"turnId\":\"trn_00000000000000000000000000000005\"}")]
    [InlineData("{\"entries\":[{\"artifactId\":\"opn_00000000000000000000000000000006\",\"messageSeq\":4,\"rung\":\"ResultStub\"}],\"request\":2,\"turnId\":\"trn_00000000000000000000000000000005\"}")]
    public void A_ledger_entry_names_its_rung_and_its_artifact_in_their_one_spelling(string json)
    {
        JournalException error = Assert.Throws<JournalException>(() => EventRegistry.Decode(EventTypes.ContextReduced, 1, Encoding.UTF8.GetBytes(json)));

        Assert.Equal(ErrorCodes.PayloadInvalid, error.Code);
    }

    [Fact]
    public void No_registered_type_is_in_the_reserved_family_so_the_sentinel_stays_unknown()
    {
        Assert.DoesNotContain(EventRegistry.All, static d => d.Type.StartsWith(EventTypes.ReservedFamily, StringComparison.Ordinal));
        Assert.StartsWith(EventTypes.ReservedFamily, NeverRegistered.EventType, StringComparison.Ordinal);
        Assert.False(EventRegistry.TryFind(NeverRegistered.EventType, out _));
    }

    [Fact]
    public void The_registry_refuses_to_describe_a_type_of_the_reserved_family()
    {
        Assert.Throws<InvalidOperationException>(() =>
            EventRegistry.Describe(NeverRegistered.EventType, StreamKind.Session, Ag1.Contracts.Json.JournalJsonContext.Default.SessionClosed));
        Assert.Equal("session.closed", EventRegistry.Describe("session.closed", StreamKind.Session, Ag1.Contracts.Json.JournalJsonContext.Default.SessionClosed).Type);
    }

    [Fact]
    public void An_unknown_type_is_rejected()
    {
        JournalException error = Assert.Throws<JournalException>(() => EventRegistry.Decode(NeverRegistered.EventType, 1, "{}"u8));

        Assert.Equal(ErrorCodes.UnknownEventType, error.Code);
        Assert.False(EventRegistry.TryFind(NeverRegistered.EventType, out _));
        Assert.False(EventRegistry.TryFind("OP.PROPOSED", out _));
    }

    [Fact]
    public void A_newer_schema_version_is_too_new_and_an_older_one_does_not_exist()
    {
        JournalException tooNew = Assert.Throws<JournalException>(() => EventRegistry.Decode(EventTypes.SessionClosed, 2, "{}"u8));
        JournalException none = Assert.Throws<JournalException>(() => EventRegistry.Decode(EventTypes.SessionClosed, 0, "{}"u8));

        Assert.Equal(ErrorCodes.JournalSchemaTooNew, tooNew.Code);
        Assert.Equal(ErrorClass.Integrity, tooNew.Class);
        Assert.Equal(ErrorCodes.PayloadInvalid, none.Code);
    }

    [Theory]
    [InlineData("{ \"epoch\":2}")]
    [InlineData("{\"epoch\":2} ")]
    [InlineData("{\"epoch\":2,\"epoch\":2}")]
    [InlineData("{\"epoch\":-0}")]
    [InlineData("{\"\\u0065poch\":2}")]
    public void A_payload_that_is_not_in_its_one_canonical_form_is_rejected(string json)
    {
        JournalException error = Assert.Throws<JournalException>(() => EventRegistry.Decode(EventTypes.JournalEpochClosed, 1, Encoding.UTF8.GetBytes(json)));

        Assert.Equal(ErrorCodes.PayloadNotCanonical, error.Code);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"epoch\":\"2\"}")]
    [InlineData("{\"epoch\":2.5}")]
    [InlineData("{\"epoch\":null}")]
    [InlineData("[2]")]
    [InlineData("null")]
    [InlineData("2")]
    public void A_payload_that_does_not_match_the_record_is_rejected(string json)
    {
        JournalException error = Assert.Throws<JournalException>(() => EventRegistry.Decode(EventTypes.JournalEpochClosed, 1, Encoding.UTF8.GetBytes(json)));

        Assert.Equal(ErrorCodes.PayloadInvalid, error.Code);
    }

    [Theory]
    [InlineData("{\"operationId\":\"OPN_00000000000000000000000000000001\",\"reason\":\"EpochFenced\"}")]
    [InlineData("{\"operationId\":\"tkt_00000000000000000000000000000001\",\"reason\":\"EpochFenced\"}")]
    [InlineData("{\"operationId\":\"opn_00000000000000000000000000000001\",\"reason\":\"epochFenced\"}")]
    [InlineData("{\"operationId\":\"opn_00000000000000000000000000000001\",\"reason\":0}")]
    [InlineData("{\"operationId\":\"opn_00000000000000000000000000000001\",\"reason\":\"0\"}")]
    [InlineData("{\"operationId\":\"opn_00000000000000000000000000000001\",\"reason\":\"Nonsense\"}")]
    [InlineData("{\"operationId\":7,\"reason\":\"EpochFenced\"}")]
    public void Identifiers_and_enumerations_have_exactly_one_spelling(string json)
    {
        JournalException error = Assert.Throws<JournalException>(() => EventRegistry.Decode(EventTypes.OpVoided, 1, Encoding.UTF8.GetBytes(json)));

        Assert.Equal(ErrorCodes.PayloadInvalid, error.Code);
    }

    [Theory]
    [InlineData("2026-01-01T00:00:30Z")]
    [InlineData("2026-01-01T00:00:30.0000000+00:00")]
    [InlineData("2026-01-01 00:00:30.0000000Z")]
    public void Timestamps_and_digests_have_exactly_one_spelling(string expires)
    {
        string json = "{\"actionDigest\":\"sha256:6b86b273ff34fce19d6b804eff5a3f5747ada4eaa22f1d49c01e52ddb7875b4b\",\"expiresUtc\":\"" + expires
            + "\",\"operationId\":\"opn_00000000000000000000000000000001\",\"ticketId\":\"tkt_00000000000000000000000000000003\"}";
        string badDigest = "{\"actionDigest\":\"6b86b273ff34fce19d6b804eff5a3f5747ada4eaa22f1d49c01e52ddb7875b4b\",\"approvalId\":\"apr_00000000000000000000000000000002\",\"operationId\":\"opn_00000000000000000000000000000001\"}";

        Assert.Equal(ErrorCodes.PayloadInvalid, Assert.Throws<JournalException>(() => EventRegistry.Decode(EventTypes.TicketIssued, 1, Encoding.UTF8.GetBytes(json))).Code);
        Assert.Equal(ErrorCodes.PayloadInvalid, Assert.Throws<JournalException>(() => EventRegistry.Decode(EventTypes.ApprovalConsumed, 1, Encoding.UTF8.GetBytes(badDigest))).Code);
    }

    [Fact]
    public void An_undefined_enumeration_value_cannot_be_written() =>
        Assert.ThrowsAny<Exception>(static () => EventRegistry.Encode(new SessionSuspended((SuspendReason)99)));

    [Fact]
    public void A_launch_carries_the_executables_identity_and_one_written_before_revision_13_reads_back_unchanged()
    {
        (_, EventPayload old, string oldJson) = Sample(EventTypes.ContainmentLaunched);
        ContainmentLaunched launched = (ContainmentLaunched)old with
        {
            ExecutableVolumeSerial = "00000000c0dec0de",
            ExecutableFileId = "000000000000000000000000000e5e00",
            ExecutableSize = 289_792,
        };

        string json = Json(launched);

        Assert.Contains("\"executableFileId\":\"000000000000000000000000000e5e00\",", json, StringComparison.Ordinal);
        Assert.Contains("\"executableSize\":289792,", json, StringComparison.Ordinal);
        Assert.Contains("\"executableVolumeSerial\":\"00000000c0dec0de\",", json, StringComparison.Ordinal);
        Assert.Equal(launched, EventRegistry.Decode(EventTypes.ContainmentLaunched, 1, Encoding.UTF8.GetBytes(json)));

        // ADR-14: the members are optional, so a launch stored before revision 13 decodes, and encodes byte for byte as written.
        Assert.Equal(old, EventRegistry.Decode(EventTypes.ContainmentLaunched, 1, Encoding.UTF8.GetBytes(oldJson)));
        Assert.Equal(oldJson, Json(old));
    }

    [Fact]
    public void A_child_sessions_creation_names_its_parent_and_subagent_as_optional_members()
    {
        (_, EventPayload old, string oldJson) = Sample(EventTypes.SessionCreated);
        var created = (SessionCreated)old with { ParentSessionId = new SessionId(3), SubagentId = new SubagentId(4) };

        string json = Json(created);

        Assert.Contains("\"parentSessionId\":\"" + TypedId.Format(new SessionId(3)) + "\"", json, StringComparison.Ordinal);
        Assert.Contains("\"subagentId\":\"" + TypedId.Format(new SubagentId(4)) + "\"", json, StringComparison.Ordinal);
        Assert.Equal(created, EventRegistry.Decode(EventTypes.SessionCreated, 1, Encoding.UTF8.GetBytes(json)));

        // ADR-14: a session created before schema 6 names neither, and encodes byte for byte as written.
        Assert.Equal(oldJson, Json(old));
    }

    [Fact]
    public void A_turn_end_carries_its_stall_triple_as_three_optional_members()
    {
        Sha256Digest one = Sha256Digest.Compute("1"u8);
        Sha256Digest two = Sha256Digest.Compute("2"u8);
        var ended = new TurnEnded(new TurnId(5), TurnOutcome.EndTurn, SourceRevision: one, VerificationStatus: two, Progress: one);

        string json = Json(ended);

        Assert.Equal(
            "{\"outcome\":\"EndTurn\",\"progress\":\"" + one + "\",\"sourceRevision\":\"" + one + "\",\"turnId\":\"" + TypedId.Format(new TurnId(5))
                + "\",\"verificationStatus\":\"" + two + "\"}",
            json);
        Assert.Equal(ended, EventRegistry.Decode(EventTypes.TurnEnded, 1, Encoding.UTF8.GetBytes(json)));

        // ADR-14: a turn end stored before schema 6 has no triple, decodes, and encodes byte for byte as written.
        (_, EventPayload old, string oldJson) = Sample(EventTypes.TurnEnded);
        Assert.Equal(old, EventRegistry.Decode(EventTypes.TurnEnded, 1, Encoding.UTF8.GetBytes(oldJson)));
    }

    private static (string Type, EventPayload Payload, string Json) Sample(string type) =>
        SamplePayloads.All.Single(s => string.Equals(s.Type, type, StringComparison.Ordinal));

    private static string Json(EventPayload payload) => Encoding.UTF8.GetString(EventRegistry.Encode(payload));
}
