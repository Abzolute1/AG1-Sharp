using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// Audit 2026-12-02, C4: a toolchain is granted and revoked through the Host, by an owner who is shown exactly what every
/// container may then read and run, with the approval spent in the batch that records the change; an automation connection
/// cannot; and detection proposes the machine's standard installs without running any of them.
/// </summary>
public sealed class ToolchainControlTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_toolchain_grant_and_its_revoke_ask_the_owner_and_spend_each_approval_with_the_change()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string tools = bench.NewDirectory("tools");
        Directory.CreateDirectory(Path.Combine(tools, "bin"));
        await File.WriteAllTextAsync(Path.Combine(tools, "bin", "tool.exe"), "x", Ct);
        TestClient owner = await bench.ConnectAsync();

        ToolchainListBody granted = await owner.CallAsync<ToolchainPathBody, ToolchainListBody>(UiMethods.ToolchainGrant, new ToolchainPathBody(tools));
        ApprovalRequestedBody asked = Assert.Single(owner.ControlQuestions);
        ToolchainListBody listed = await owner.CallAsync<EmptyBody, ToolchainListBody>(UiMethods.ToolchainList, new EmptyBody());
        ToolchainListBody revoked = await owner.CallAsync<ToolchainPathBody, ToolchainListBody>(UiMethods.ToolchainRevoke, new ToolchainPathBody(tools));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();

        // The owner sees the toolchain's own subject and exactly what containers may run; the identity is a detail.
        Assert.Equal((ApprovalSubjects.ToolchainGrant, ToolEffect.HostControl), (asked.Subject, asked.Effect));
        Assert.Equal(["Toolchain", "Kind", "Access", "Search path", "Identity"], asked.Fields.Select(static field => field.Label), StringComparer.Ordinal);
        Assert.Equal([null, null, null, null, true], asked.Fields.Select(static field => field.Detail));
        Assert.Equal(tools, asked.Fields[0].Value);
        Assert.Equal(tools + "; " + Path.Combine(tools, "bin"), asked.Fields[3].Value);
        Assert.Contains("Every container of every workspace", asked.Fields[2].Value, StringComparison.Ordinal);

        ToolchainBody toolchain = Assert.Single(granted.Toolchains);
        Assert.Equal((tools, ToolchainRoles.Programs, true), (toolchain.Path, toolchain.Role, toolchain.EntryAdded));
        Assert.Equal([tools, Path.Combine(tools, "bin")], toolchain.SearchDirectories);
        Assert.Equal(granted, listed, ToolchainListComparer.Instance);
        Assert.Empty(revoked.Toolchains);

        // Schema 10 journals each question under the workspace grant's subject, on a stream of its own, spent with the change.
        ApprovalControlRequested[] requested = [.. events.OfType<ApprovalControlRequested>()];
        Assert.Equal(2, requested.Length);
        Assert.All(requested, static question => Assert.Equal(ApprovalSubjects.WorkspaceGrant, question.Subject));
        Assert.IsType<ToolchainGranted>(events[IndexOf<ApprovalControlConsumed>(events, 0) + 1]);
        Assert.IsType<ToolchainRevoked>(events[IndexOf<ApprovalControlConsumed>(events, 1) + 1]);
        Assert.Empty(await bench.Grants.ListToolchainsAsync(Ct));
    }

    [Fact]
    public async Task A_denied_toolchain_grant_changes_nothing_and_an_automation_connection_cannot_ask()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string tools = bench.NewDirectory("tools");
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(Contracts.Ipc.IpcProtocol.AutomationRole);
        owner.OnControlQuestion = static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Deny);

        HostCallException denied = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<ToolchainPathBody, ToolchainListBody>(UiMethods.ToolchainGrant, new ToolchainPathBody(tools)));
        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<ToolchainPathBody, ToolchainListBody>(UiMethods.ToolchainGrant, new ToolchainPathBody(tools)));
        ToolchainListBody listed = await automation.CallAsync<EmptyBody, ToolchainListBody>(UiMethods.ToolchainList, new EmptyBody());

        Assert.Equal(ErrorCodes.ActionDenied.Value, denied.Code);
        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, refused.Code);
        Assert.Empty(listed.Toolchains);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Single(events.OfType<ApprovalDenied>());
        Assert.Empty(events.OfType<ToolchainGranted>());
        Assert.Empty(await bench.Grants.ListToolchainsAsync(Ct));
    }

    [Fact]
    public async Task Detection_proposes_the_sdk_where_it_is_installed_and_says_why_what_cannot_be_granted_cannot()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient automation = await bench.ConnectAsync(Contracts.Ipc.IpcProtocol.AutomationRole);

        ToolchainDetectBody found = await automation.CallAsync<EmptyBody, ToolchainDetectBody>(UiMethods.ToolchainDetect, new EmptyBody());

        string sdk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");
        ToolchainCandidateBody dotnet = Assert.Single(found.Candidates, candidate => string.Equals(candidate.Path, sdk, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(("dotnet", ToolchainRoles.Programs, false, null), (dotnet.Kind, dotnet.Role, dotnet.Granted, dotnet.Refusal));
        Assert.All(found.Candidates, static candidate => Assert.DoesNotContain(@"\WindowsApps", candidate.Path, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(found.Candidates.Count, found.Candidates.Select(static candidate => candidate.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Empty(await bench.Grants.ListToolchainsAsync(Ct));
    }

    private static int IndexOf<T>(IReadOnlyList<EventPayload> events, int occurrence) =>
        events.Select(static (payload, index) => (payload, index)).Where(static pair => pair.payload is T).ElementAt(occurrence).index;

    /// <summary>Compares two listings by their entries, element by element.</summary>
    private sealed class ToolchainListComparer : IEqualityComparer<ToolchainListBody>
    {
        public static readonly ToolchainListComparer Instance = new();

        public bool Equals(ToolchainListBody? x, ToolchainListBody? y) =>
            x is not null && y is not null && x.Toolchains.Count == y.Toolchains.Count
            && x.Toolchains.Zip(y.Toolchains).All(static pair => string.Equals(pair.First.Path, pair.Second.Path, StringComparison.Ordinal) && string.Equals(pair.First.Role, pair.Second.Role, StringComparison.Ordinal)
                && pair.First.EntryAdded == pair.Second.EntryAdded && pair.First.SearchDirectories.SequenceEqual(pair.Second.SearchDirectories, StringComparer.Ordinal));

        public int GetHashCode(ToolchainListBody obj) => obj.Toolchains.Count;
    }
}
