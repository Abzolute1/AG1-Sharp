using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Tests.Digests;

/// <summary>
/// The digests of the host-control actions (design spec P3.5 batch 3, S-P3-28): canonical JSON that names its
/// subject and binds everything the owner is shown, so that an action other than the one shown has another digest.
/// </summary>
public sealed class ControlDigestsTests
{
    private static readonly GrantPlan Plan = new(new WorkspaceId(0x51), @"C:\work", 0xcafef00d, 0xbeef);
    private static readonly PolicyRevision Before = PolicyDocument.Default.Revision;
    private static readonly PolicyChange ToAutonomous = new(SessionMode.Autonomous, [], [], [], []);

    [Fact]
    public void A_grant_digest_is_the_SHA_256_of_its_canonical_form()
    {
        const string Canonical = """{"fileId":"0000000000000000000000000000beef","path":"C:\\work","subject":"workspace.grant","volumeSerial":"00000000cafef00d"}""";

        Assert.Equal(new Sha256Digest(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical))), ControlDigests.Grant(Plan));
    }

    [Fact]
    public void A_grant_binds_the_path_the_volume_and_the_file_id_but_not_the_id_chosen_for_the_workspace()
    {
        Sha256Digest shown = ControlDigests.Grant(Plan);

        Assert.NotEqual(shown, ControlDigests.Grant(Plan with { RootPath = @"C:\work2" }));
        Assert.NotEqual(shown, ControlDigests.Grant(Plan with { VolumeSerial = 1 }));
        Assert.NotEqual(shown, ControlDigests.Grant(Plan with { FileId = 1 }));
        Assert.Equal(shown, ControlDigests.Grant(Plan with { WorkspaceId = new WorkspaceId(0x52) }));
    }

    [Fact]
    public void A_revoke_binds_the_workspace_and_its_root_and_differs_from_every_grant()
    {
        Sha256Digest revoke = ControlDigests.Revoke(Plan.WorkspaceId, Plan.RootPath);

        Assert.NotEqual(revoke, ControlDigests.Revoke(new WorkspaceId(0x52), Plan.RootPath));
        Assert.NotEqual(revoke, ControlDigests.Revoke(Plan.WorkspaceId, @"C:\other"));
        Assert.NotEqual(revoke, ControlDigests.Grant(Plan));
    }

    [Fact]
    public void A_policy_change_binds_the_revision_before_the_whole_change_and_the_revision_after()
    {
        PolicyRevision after = PolicyDocument.Default.WithMode(SessionMode.Autonomous).Revision;
        Sha256Digest shown = ControlDigests.PolicySet(Before, ToAutonomous, after);
        EgressAllowEntry entry = EgressAllowEntry.Create("example.com");
        var rule = new PolicyRule("write", [new ArgumentPredicate("path", PredicateKind.Prefix, "docs/")]);

        Assert.NotEqual(shown, ControlDigests.PolicySet(after, ToAutonomous, after));
        Assert.NotEqual(shown, ControlDigests.PolicySet(Before, ToAutonomous, Before));
        Assert.NotEqual(shown, ControlDigests.PolicySet(Before, ToAutonomous with { Mode = SessionMode.ReadOnly }, after));
        Assert.NotEqual(shown, ControlDigests.PolicySet(Before, ToAutonomous with { AddEgress = [entry] }, after));
        Assert.NotEqual(shown, ControlDigests.PolicySet(Before, ToAutonomous with { RemoveEgress = [entry] }, after));
        Assert.NotEqual(shown, ControlDigests.PolicySet(Before, ToAutonomous with { AddRules = [rule] }, after));
        Assert.NotEqual(shown, ControlDigests.PolicySet(Before, ToAutonomous with { RemoveRules = [rule] }, after));
        Assert.Equal(shown, ControlDigests.PolicySet(Before, new PolicyChange(SessionMode.Autonomous, [], [], [], []), after));
    }

    [Fact]
    public void A_tools_trust_is_the_SHA_256_of_its_canonical_form_and_binds_each_part()
    {
        Sha256Digest metadata = Sha256Digest.Compute("metadata"u8);
        string canonical = "{\"effect\":\"read\",\"metadataDigest\":\"" + metadata + "\",\"permission\":\"allow\",\"tool\":\"echo\"}";
        Sha256Digest trust = ControlDigests.McpToolTrust("echo", metadata, "allow", "read");

        Assert.Equal(new Sha256Digest(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))), trust);
        Assert.NotEqual(trust, ControlDigests.McpToolTrust("add", metadata, "allow", "read"));
        Assert.NotEqual(trust, ControlDigests.McpToolTrust("echo", Sha256Digest.Compute("other"u8), "allow", "read"));
        Assert.NotEqual(trust, ControlDigests.McpToolTrust("echo", metadata, "ask", "read"));
        Assert.NotEqual(trust, ControlDigests.McpToolTrust("echo", metadata, "allow", "write"));
    }
}
