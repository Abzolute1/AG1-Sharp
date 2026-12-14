using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Host.Tests.Support;
using Ag1.Security.Windows.Profiles;
using Ag1.Security.Windows.Secrets;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>host.uninstall</c> (P8.4 contract 5; plan revision 124, design notes H3): the owner is shown what is
/// undone, approved it is undone with the approval spent alone first and the Host stops; denied nothing changes. Each revoked
/// workspace's own profile goes with its grant, as <c>workspace.revoke</c>'s does, so the count of profiles deleted afterwards is
/// 0 here; uninstall then deletes only the profiles its own journal granted, never another installation's (plan revision 130, H9).
/// </summary>
public sealed class UninstallTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Approved_every_workspace_is_revoked_after_the_approval_is_spent_and_the_host_stops()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody first = await owner.GrantAsync(bench.NewDirectory("first"));
        WorkspaceInfoBody second = await owner.GrantAsync(bench.NewDirectory("second"));

        HostUninstallResultBody done = await owner.CallAsync<HostUninstallBody, HostUninstallResultBody>(UiMethods.HostUninstall, new HostUninstallBody(Purge: false)).WaitAsync(Bound, Ct);

        Assert.Equal((2, 0, 0, 0), (done.Workspaces, done.Toolchains, done.Profiles, done.Credentials));
        Assert.Empty(done.Kept);
        ApprovalRequestedBody asked = Assert.Single(owner.ControlQuestions, static question => string.Equals(question.Subject, ApprovalSubjects.HostUninstall, StringComparison.Ordinal));
        Assert.Equal(["Workspaces", "Toolchains", "Containers", "Vault", "Afterwards"], asked.Fields.Select(static field => field.Label), StringComparer.Ordinal);
        Assert.Contains(first.RootPath, asked.Fields[0].Value, StringComparison.Ordinal);
        Assert.Contains(second.RootPath, asked.Fields[0].Value, StringComparison.Ordinal);
        Assert.Equal("Kept.", asked.Fields[3].Value);
        await bench.Stopped.WaitAsync(Bound, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        // This question's own approval, spent before anything was undone (the grants' approvals were spent earlier).
        int consumed = Index(events, payload => payload is ApprovalControlConsumed spent && spent.ApprovalId == asked.ApprovalId && spent.ActionDigest == asked.ActionDigest);
        Assert.True(consumed >= 0);
        Assert.Equal(2, events.OfType<WorkspaceRevoked>().Count());
        Assert.All(events.OfType<WorkspaceRevoked>(), revoked => Assert.True(Index(events, payload => ReferenceEquals(payload, revoked)) > consumed));
        Assert.Empty(await bench.Grants.ListAsync(Ct));
    }

    [Fact]
    public async Task Denied_nothing_is_undone_and_the_host_keeps_serving()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        owner.OnControlQuestion = static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Deny, asked.DisplayDigests());

        _ = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<HostUninstallBody, HostUninstallResultBody>(UiMethods.HostUninstall, new HostUninstallBody(Purge: true)).WaitAsync(Bound, Ct));

        Assert.Empty((await bench.EventsAsync()).OfType<WorkspaceRevoked>());
        Assert.Equal([workspace.WorkspaceId], (await bench.Grants.ListAsync(Ct)).Select(static grant => grant.WorkspaceId));
        Assert.False(bench.Stopped.IsCompleted);
        Assert.NotEmpty((await owner.CallAsync<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, new EmptyBody())).Workspaces);
    }

    [Fact]
    public async Task With_purge_the_vaults_entries_are_shown_by_name_and_deleted()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        _ = await owner.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody("provider", "anthropic", Encoding.UTF8.GetBytes("canary-h3-purge-0123456789")));
        string prefix = WindowsVault.PrefixOf(bench.Options.DataDirectory);

        HostUninstallResultBody done = await owner.CallAsync<HostUninstallBody, HostUninstallResultBody>(UiMethods.HostUninstall, new HostUninstallBody(Purge: true)).WaitAsync(Bound, Ct);

        ApprovalRequestedBody asked = Assert.Single(owner.ControlQuestions, static question => string.Equals(question.Subject, ApprovalSubjects.HostUninstall, StringComparison.Ordinal));
        Assert.Contains(prefix + "/provider/anthropic", asked.Fields[3].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("canary-h3-purge", string.Concat(asked.Fields.Select(static field => field.Value)), StringComparison.Ordinal);
        Assert.True(done.Credentials >= 1, $"{done.Credentials} credential(s) deleted");
        Assert.Equal(0, WindowsVault.Forget(prefix));
    }

    [Fact]
    public async Task Only_the_profiles_its_own_journal_granted_are_deleted_and_never_another_installations()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody granted = await owner.GrantAsync(bench.NewDirectory("own"));

        await owner.CallAsync<WorkspaceRefBody, EmptyBody>(UiMethods.WorkspaceRevoke, new WorkspaceRefBody(granted.WorkspaceId)).WaitAsync(Bound, Ct);

        // This install's revoked grant's profiles left registered, as a killed revoke leaves them (the single one of before
        // audit 2026-12-02, one named by the workspace's id until 2026-12-03, and a container's own, C1), and another install's
        // beside them. They are registered only, never run in.
        string own = CapabilityNames.Profile(granted.WorkspaceId);
        string ownLegacy = CapabilityNames.LegacyContainerProfiles(granted.WorkspaceId)[1];
        string ownTier = CapabilityNames.ContainerProfile(await bench.Containers.StemOfAsync(granted.WorkspaceId, 0, 0, Ct), ContainmentTier.Write, ContainerRole.Tier);
        string foreign = own[..^1] + (own[^1] == '0' ? '1' : '0');
        try
        {
            AppContainerProfile.Ensure(own);
            AppContainerProfile.Ensure(ownLegacy);
            AppContainerProfile.Ensure(ownTier);
            AppContainerProfile.Ensure(foreign);

            HostUninstallResultBody done = await owner.CallAsync<HostUninstallBody, HostUninstallResultBody>(UiMethods.HostUninstall, new HostUninstallBody(Purge: false)).WaitAsync(Bound, Ct);

            Assert.Equal((0, 0, 3, 0), (done.Workspaces, done.Toolchains, done.Profiles, done.Credentials));
            Assert.False(AppContainerProfile.Exists(own));
            Assert.False(AppContainerProfile.Exists(ownLegacy));
            Assert.False(AppContainerProfile.Exists(ownTier));
            Assert.True(AppContainerProfile.Exists(foreign));
            ApprovalRequestedBody asked = Assert.Single(owner.ControlQuestions, static question => string.Equals(question.Subject, ApprovalSubjects.HostUninstall, StringComparison.Ordinal));
            Assert.Equal("3 AppContainer profile(s) of AG1 Sharp deleted.", asked.Fields[2].Value);
        }
        finally
        {
            AppContainerProfile.Delete(own);
            AppContainerProfile.Delete(ownLegacy);
            AppContainerProfile.Delete(ownTier);
            AppContainerProfile.Delete(foreign);
        }
    }

    private static int Index(IReadOnlyList<EventPayload> events, Func<EventPayload, bool> match)
    {
        for (int index = 0; index < events.Count; index++)
        {
            if (match(events[index]))
            {
                return index;
            }
        }

        return -1;
    }
}
