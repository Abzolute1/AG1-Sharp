using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Authority;
using Ag1.Domain.Canonical;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Tests.Digests;

public sealed class ActionDigestsTests
{
    private static readonly Sha256Digest Args = ActionDigests.ComputeArgsDigest("shell", "{\"command\":\"dotnet test\"}"u8);

    private static readonly ActionDescriptor Action = new(
        Tool: "shell",
        ArgsDigest: Args,
        Tier: ContainmentTier.Write,
        WorkspaceId: new WorkspaceId(0xA),
        WorkspaceMutationSeq: 4,
        PolicyRevision: new PolicyRevision(Sha256Digest.Compute("policy"u8)),
        SessionId: new SessionId(0xB),
        OperationId: new OperationId(0xC));

    [Fact]
    public void Args_digest_is_the_hash_of_tool_nul_and_canonical_arguments()
    {
        byte[] expectedInput = [.. "shell"u8, 0, .. "{\"command\":\"dotnet test\"}"u8];

        Assert.Equal(new Sha256Digest(SHA256.HashData(expectedInput)), Args);
    }

    [Fact]
    public void Args_digest_ignores_spelling_but_not_content()
    {
        Sha256Digest reordered = ActionDigests.ComputeArgsDigest("write", " { \"text\" : \"x\", \"path\" : \"a\" } "u8);
        Sha256Digest canonical = ActionDigests.ComputeArgsDigest("write", "{\"path\":\"a\",\"text\":\"x\"}"u8);
        Sha256Digest otherTool = ActionDigests.ComputeArgsDigest("edit", "{\"path\":\"a\",\"text\":\"x\"}"u8);
        Sha256Digest otherArgs = ActionDigests.ComputeArgsDigest("write", "{\"path\":\"a\",\"text\":\"y\"}"u8);

        Assert.Equal(canonical, reordered);
        Assert.NotEqual(canonical, otherTool);
        Assert.NotEqual(canonical, otherArgs);
    }

    [Fact]
    public void Args_digest_rejects_bad_arguments_and_bad_tool_names()
    {
        Assert.Throws<CanonicalJsonException>(static () => ActionDigests.ComputeArgsDigest("shell", "{\"a\":1,\"a\":2}"u8));
        Assert.Equal(ErrorCodes.TextMalformed, Assert.Throws<MalformedValueException>(static () => ActionDigests.ComputeArgsDigest(string.Empty, "{}"u8)).Code);
        Assert.Throws<MalformedValueException>(static () => ActionDigests.ComputeArgsDigest("a\0b", "{}"u8));
        Assert.Throws<MalformedValueException>(static () => ActionDigests.ComputeArgsDigest(new string('x', 257), "{}"u8));
    }

    [Fact]
    public void Action_digest_is_the_hash_of_the_documented_canonical_object()
    {
        string expectedJson =
            "{\"argsDigest\":\"" + Args + "\","
            + "\"operationId\":\"opn_0000000000000000000000000000000c\","
            + "\"policyRevision\":\"" + Sha256Digest.Compute("policy"u8) + "\","
            + "\"sessionId\":\"ses_0000000000000000000000000000000b\","
            + "\"tier\":\"Write\","
            + "\"tool\":\"shell\","
            + "\"workspaceId\":\"wsp_0000000000000000000000000000000a\","
            + "\"workspaceMutationSeq\":4}";

        Assert.True(CanonicalJson.IsCanonical(Encoding.UTF8.GetBytes(expectedJson)));
        Assert.Equal(Sha256Digest.Compute(Encoding.UTF8.GetBytes(expectedJson)), ActionDigests.ComputeActionDigest(Action));
    }

    [Fact]
    public void Action_digest_changes_when_any_of_the_eight_facts_changes()
    {
        ActionDescriptor[] variants =
        [
            Action with { Tool = "shell2" },
            Action with { ArgsDigest = Sha256Digest.Compute("other"u8) },
            Action with { Tier = ContainmentTier.WriteNet },
            Action with { WorkspaceId = new WorkspaceId(0xD) },
            Action with { WorkspaceMutationSeq = 5 },
            Action with { PolicyRevision = new PolicyRevision(Sha256Digest.Compute("policy2"u8)) },
            Action with { SessionId = new SessionId(0xE) },
            Action with { OperationId = new OperationId(0xF) },
        ];
        Sha256Digest baseline = ActionDigests.ComputeActionDigest(Action);

        Sha256Digest[] digests = [.. variants.Select(ActionDigests.ComputeActionDigest)];

        Assert.All(digests, digest => Assert.NotEqual(baseline, digest));
        Assert.Equal(8, digests.Distinct().Count());
        Assert.Equal(baseline, ActionDigests.ComputeActionDigest(Action with { }));
    }

    [Fact]
    public void Action_digest_escapes_tool_names_canonically()
    {
        ActionDescriptor unusual = Action with { Tool = "mcp:srv/tool<é>+" };
        string expectedTool = "\"tool\":\"mcp:srv/tool<é>+\"";

        Sha256Digest digest = ActionDigests.ComputeActionDigest(unusual);

        Assert.NotEqual(ActionDigests.ComputeActionDigest(Action), digest);
        Assert.Contains(expectedTool, ExpectedJson(unusual), StringComparison.Ordinal);
        Assert.Equal(Sha256Digest.Compute(Encoding.UTF8.GetBytes(ExpectedJson(unusual))), digest);
    }

    [Fact]
    public void Action_digest_requires_a_real_tier_and_a_sane_counter()
    {
        Assert.Throws<MalformedValueException>(static () => ActionDigests.ComputeActionDigest(Action with { Tier = ContainmentTier.None }));
        Assert.Throws<MalformedValueException>(static () => ActionDigests.ComputeActionDigest(Action with { Tier = (ContainmentTier)9 }));
        Assert.Throws<ArgumentOutOfRangeException>(static () => ActionDigests.ComputeActionDigest(Action with { WorkspaceMutationSeq = -1 }));
        Assert.Throws<MalformedValueException>(static () => ActionDigests.ComputeActionDigest(Action with { Tool = "a\nb" }));
    }

    [Fact]
    public void Idempotency_key_is_the_hash_of_the_documented_byte_string()
    {
        var session = new SessionId(1);
        var turn = new TurnId(2);
        byte[] expectedInput =
        [
            .. "op"u8, 0,
            .. "ses_00000000000000000000000000000001"u8, 0,
            .. "trn_00000000000000000000000000000002"u8, 0,
            .. "toolu_01"u8, 0,
            .. Args.ToArray(),
        ];

        Assert.Equal(
            new Sha256Digest(SHA256.HashData(expectedInput)),
            ActionDigests.ComputeIdempotencyKey(session, turn, "toolu_01", Args));
    }

    [Fact]
    public void Idempotency_key_changes_with_every_input()
    {
        var session = new SessionId(1);
        var turn = new TurnId(2);
        Sha256Digest baseline = ActionDigests.ComputeIdempotencyKey(session, turn, "call", Args);

        Assert.Equal(baseline, ActionDigests.ComputeIdempotencyKey(session, turn, "call", Args));
        Assert.NotEqual(baseline, ActionDigests.ComputeIdempotencyKey(new SessionId(9), turn, "call", Args));
        Assert.NotEqual(baseline, ActionDigests.ComputeIdempotencyKey(session, new TurnId(9), "call", Args));
        Assert.NotEqual(baseline, ActionDigests.ComputeIdempotencyKey(session, turn, "call2", Args));
        Assert.NotEqual(baseline, ActionDigests.ComputeIdempotencyKey(session, turn, "call", Sha256Digest.Zero));
        Assert.Throws<MalformedValueException>(() => ActionDigests.ComputeIdempotencyKey(session, turn, "a\0b", Args));
        Assert.Throws<MalformedValueException>(() => ActionDigests.ComputeIdempotencyKey(session, turn, string.Empty, Args));
    }

    [Fact]
    public void Full_rights_call_id_adds_its_suffix_or_hashes_a_long_call_id()
    {
        Assert.Equal("r2:call/full-rights", ActionDigests.FullRightsCallId("r2:call"));

        string longId = new('x', 257);
        string replay = ActionDigests.FullRightsCallId(longId);
        Assert.StartsWith("full-rights:", replay, StringComparison.Ordinal);
        Assert.Equal("full-rights:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(longId))), replay);
        Assert.InRange(replay.Length, 1, 256);
    }

    private static string ExpectedJson(ActionDescriptor action) =>
        "{\"argsDigest\":\"" + action.ArgsDigest + "\","
        + "\"operationId\":\"" + action.OperationId + "\","
        + "\"policyRevision\":\"" + action.PolicyRevision + "\","
        + "\"sessionId\":\"" + action.SessionId + "\","
        + "\"tier\":\"" + action.Tier + "\","
        + "\"tool\":\"" + action.Tool + "\","
        + "\"workspaceId\":\"" + action.WorkspaceId + "\","
        + "\"workspaceMutationSeq\":" + action.WorkspaceMutationSeq.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}";
}
