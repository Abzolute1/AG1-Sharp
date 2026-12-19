using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Host.Events;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Tools.Catalog;

namespace Ag1.Host.Tests.Sessions;

/// <summary>
/// Standard runs commands without asking only because they are contained (2026-12-03, <c>AccessLevels</c>): a command that asks
/// nobody runs in the write tier's container, writes the folder, and cannot write anywhere else.
/// </summary>
public sealed class StandardContainmentTests
{
    [Fact]
    public async Task In_standard_a_command_runs_unasked_in_the_write_tier_container_and_cannot_write_outside_the_folder()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        string elsewhere = bench.NewDirectory("elsewhere");
        string outside = Path.Combine(elsewhere, "outside.txt");
        TestClient owner = await bench.ConnectAsync();
        owner.OnApproval = static asked => new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Deny);
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        string command = $"Set-Content -LiteralPath inside.txt -Value x; try {{ Set-Content -LiteralPath '{outside}' -Value x -ErrorAction Stop; 'WROTE OUTSIDE' }} catch {{ 'BLOCKED OUTSIDE' }}";
        string transcript = HostBench.Script(ModelScript.Call(("c1", "shell", "{\"command\":\"" + command.Replace("\\", "\\\\", StringComparison.Ordinal) + "\"}")), ModelScript.Say("Done."));
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript);

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Write both.");

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Empty(owner.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested));
        Assert.True(File.Exists(Path.Combine(root, "inside.txt")));
        Assert.False(File.Exists(outside));
        Assert.Contains(events.OfType<ContainmentLaunched>(), static launched => launched.Tier == ContainmentTier.Write && launched.CapabilitySids.Count > 0);
        Assert.DoesNotContain(events.OfType<ContainmentLaunched>(), static launched => launched.Tier == ContainmentTier.HostControl);
        Domain.Ids.OperationId shellOperation = Assert.Single(events.OfType<OpProposed>(), static proposed => string.Equals(proposed.Kind, "shell", StringComparison.Ordinal)).OperationId;
        Assert.Equal(Domain.StateMachines.AuthorizationBasis.Policy, Assert.Single(events.OfType<OpAuthorized>(), authorized => authorized.OperationId == shellOperation).Basis);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task In_standard_a_blocked_command_runs_with_the_user_s_rights_once_only_after_explicit_approval(bool approve)
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        TestClient owner = await bench.ConnectAsync();
        string marker = Path.Combine(root, "ran-as-user.txt");
        bool? ranBeforeAnswer = null;
        owner.OnApproval = asked =>
        {
            ranBeforeAnswer = File.Exists(marker);
            return approve
                ? new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Approve, asked.DisplayDigests())
                : new ApprovalAnswerBody(asked.ApprovalId, asked.ActionDigest, ApprovalDecision.Deny);
        };

        WorkspaceInfoBody workspace = await owner.GrantAsync(root);

        // The output a restore without network prints: the sandbox's hint names the network, which the user's own rights have.
        const string Command = "if ($env:AG1S_TIER -eq 'T4') { Add-Content -LiteralPath ran-as-user.txt -Value x; 'ok' } else { 'error NU1301: Unable to load the service index'; exit 1 }";
        string transcript = HostBench.Script(ModelScript.Call(("c1", "shell", "{\"command\":\"" + Command.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"}")), ModelScript.Say("Done."));
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, transcript);

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Restore.");

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        ApprovalRequestedBody asked = Assert.Single(owner.EventsOf<ApprovalRequestedBody>(UiMethods.ApprovalRequested));
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Equal(("shell", ContainmentTier.HostControl, Domain.Policy.AskReason.FullRights), (asked.Tool, asked.Tier, Assert.Single(asked.Reasons)));
        Assert.False(ranBeforeAnswer);
        ContainmentLaunched[] replays = [.. events.OfType<ContainmentLaunched>().Where(static launched => launched.Tier == ContainmentTier.HostControl)];
        if (!approve)
        {
            Assert.Empty(replays);
            Assert.False(File.Exists(marker));
            return;
        }

        Assert.Empty(Assert.Single(replays).CapabilitySids);
        Assert.Equal(["x"], await File.ReadAllLinesAsync(marker, TestContext.Current.CancellationToken));

        var conversations = new ConversationReader(bench.Reader, bench.Blobs, ToolCatalog.CreateDefault());
        ConversationCallBody shown = Assert.Single(Assert.Single((await conversations.ReadAsync(new ConversationReadBody(session.SessionId, 1), TestContext.Current.CancellationToken)).Turns).Answers.SelectMany(static answer => answer.Calls ?? []));
        Domain.Ids.OperationId replay = Assert.IsType<OpProposed>(events.OfType<OpProposed>().Last()).OperationId;
        Assert.Equal((CallOutcomes.Done, replay), (shown.Outcome, shown.Operation));
        Assert.Contains("full-rights replay", shown.Detail, StringComparison.Ordinal);

        // A reader is told so in a member of its own (2026-12-10), with how long that run took.
        Assert.Equal(true, shown.FullRights);
        Assert.NotNull(shown.ElapsedMs);
    }
}
