using System.Text.RegularExpressions;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Profiles;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Grants;

/// <summary>
/// A data folder written before the containers were renamed (2026-12-03, <c>ag1s.ws.&lt;id&gt;.tN</c> to <c>ag1s.ct.&lt;key&gt;.tN</c>)
/// needs no migration: what a grant puts on the user's folder and what the journal records name the workspace's capabilities, which
/// derive from the workspace id and did not change; no access list names a container. The new build takes such a grant as it is,
/// and its revoke takes off exactly what the old build put on and deletes the profiles of the old names. No container is started.
/// </summary>
public sealed partial class OldNamingUpgradeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_grant_the_old_naming_made_is_in_force_unchanged_and_its_revoke_leaves_the_folder_exactly_as_before()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string root = fixture.NewDirectory("workspace");
        string before = DirectoryAcl.ReadSddl(root);

        // Exactly what the old build wrote: the journaled grant, its two entries on the folder, and its containers' profiles.
        WorkspaceId id = WorkspaceId.New(fixture.Journal.Ids);
        GrantPlan plan = await fixture.Store.PrepareGrantAsync(root, Ct);
        var old = new WorkspaceGrant(
            id,
            plan.RootPath,
            plan.VolumeSerial,
            plan.FileId,
            CapabilitySids.Derive(CapabilityNames.WorkspaceRead(id)),
            CapabilitySids.Derive(CapabilityNames.WorkspaceWrite(id)),
            CapabilityNames.Profile(id),
            before);
        string[] oldProfiles = [old.ProfileName, .. CapabilityNames.LegacyContainerProfiles(id)];
        Ag1.Testing.Manifest.TestManifest.CreatingProfiles(oldProfiles);
        await fixture.Record.WorkspaceGrantedAsync(old, [], hardLinkedFiles: 0, consumption: null, Ct);
        DirectoryAcl.GrantWorkspace(root, old.ReadSid, old.WriteSid);
        await fixture.Record.WorkspaceVerifiedAsync(old, Ct);
        foreach (string name in oldProfiles)
        {
            AppContainerProfile.Ensure(name);
        }

        // The new build reads it as in force, unchanged, and the capabilities its launches would carry are the ones on the folder.
        Assert.Equal([old], await fixture.Store.ListAsync(Ct));
        string granted = DirectoryAcl.ReadSddl(root);
        string[] added = [.. Sids().Matches(granted).Select(static match => match.Value).Except(Sids().Matches(before).Select(static match => match.Value), StringComparer.OrdinalIgnoreCase).Distinct(StringComparer.OrdinalIgnoreCase)];
        Assert.Equal(new[] { old.ReadSid, old.WriteSid }.Order(StringComparer.OrdinalIgnoreCase), added.Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        Assert.All(added, static sid => Assert.StartsWith("S-1-15-3-", sid, StringComparison.Ordinal));
        IReadOnlyList<string> carried = CapabilitySids.ForTier(ContainmentTier.Write, id, fixture.NewSession());
        Assert.Contains(old.ReadSid, carried, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(old.WriteSid, carried, StringComparer.OrdinalIgnoreCase);

        // Neither an old container nor a new one is named on the folder.
        string[] containers = [.. oldProfiles, .. CapabilityNames.ContainerProfiles(await fixture.StemOfAsync(old))];
        Assert.All(containers.Select(AppContainerProfile.SidOf), sid => Assert.DoesNotContain(sid, granted, StringComparison.OrdinalIgnoreCase));

        await fixture.Store.RevokeAsync(id, Ct);

        Assert.Equal(before, DirectoryAcl.ReadSddl(root), StringComparer.Ordinal);
        Assert.All(oldProfiles, static name => Assert.False(AppContainerProfile.Exists(name), name));
        Assert.Empty(await fixture.Store.ListAsync(Ct));
        Ag1.Testing.Manifest.TestManifest.DeletedProfiles(oldProfiles);
    }

    [GeneratedRegex(@"S-1-15-[23]-[0-9-]+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex Sids();
}
