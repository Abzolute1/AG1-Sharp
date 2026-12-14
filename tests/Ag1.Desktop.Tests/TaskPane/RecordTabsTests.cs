using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Presentation.TaskPane;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Host.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Desktop.Tests.TaskPane;

/// <summary>
/// The Evidence, Episodes and Plans tabs (plan revision 80, design notes C25): an episode the model opens
/// and closes through a real Host, settled in its row; and each row's words, from events written here as test data.
/// </summary>
public sealed class RecordTabsTests
{
    private const int TestTimeoutMs = 120_000;

    [Fact(Timeout = TestTimeoutMs)]
    public async Task An_episode_opened_then_closed_reads_as_one_row_with_its_outcome()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("e1", "episode", """{"op":"open","title":"Fix the flaky cache test"}""")),
            ModelScript.Call(("e2", "episode", """{"op":"close","outcome":"partial"}""")),
            ModelScript.Say("Done.")));
        // episode is shown to a session with a goal (row D-P8-102), so the episode is opened in the turn that starts one.
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Fix it", ["the cache test passes"]));
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(shell, static view => view.Sessions.Count > 0, TestContext.Current.CancellationToken);
        shell.SelectedSession = shell.Sessions.Single(row => string.Equals(row.SessionId, TypedId.Format(session.SessionId), StringComparison.Ordinal));
        JournalViewModel journal = shell.TaskPane!.Journal;

        await journal.LoadAsync(TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(shell, _ => ui.Read(() => journal.Episodes.Count == 1 && !journal.IsReading), TestContext.Current.CancellationToken);

        (HistoryRow[] events, RecordRow episode, bool noEpisodes, bool noPlans, int plans) = ui.Read(() => (journal.Events.ToArray(), journal.Episodes[0], journal.HasNoEpisodes, journal.HasNoPlans, journal.Plans.Count));
        Assert.Contains(events, static row => string.Equals(row.Words, "Episode closed", StringComparison.Ordinal));
        Assert.Equal(("Episode partial", "Fix the flaky cache test", "no claims"), (episode.Heading, episode.Title, episode.Detail));
        Assert.Equal((false, true, 0), (noEpisodes, noPlans, plans));
    }

    [Fact]
    public void Receipts_artifacts_leases_and_plans_are_said_in_words()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var ids = new SequentialIdSource();
            DateTimeOffset at = new(2026, 11, 22, 7, 5, 0, TimeSpan.Zero);
            var receipt = new VerificationRecorded(VerificationId.New(ids), OperationId.New(ids), "dotnet-test", VerifierKind.Test, Sha256Digest.Compute("c"u8), Sha256Digest.Compute("a"u8), 1, VerificationStatus.Failed, Sha256Digest.Compute("b"u8), Sha256Digest.Compute("b"u8), ArtifactId.New(ids), Baseline: true, [], Results: new TestResults(12, 1, ["A.Fails"]));
            RecordRow check = RecordRow.Of(receipt, at);
            Assert.Equal(("Check failed", "dotnet-test (test)", "exit code 1 · 12 tests, 1 failed, 1 skipped · baseline"), (check.Heading, check.Title, check.Detail));

            ArtifactId stored = ArtifactId.New(ids);
            RecordRow artifact = RecordRow.Of(new ArtifactRecorded(stored, ArtifactKind.Result, Sha256Digest.Compute("x"u8), 20_480, "read", FileReference: "src/app.cs", Lines: "1-40"), at);
            Assert.Equal(("src/app.cs 1-40", "from read · 20 KiB"), (artifact.Title, artifact.Detail));
            Assert.StartsWith("Artifact: ", artifact.Heading, StringComparison.Ordinal);

            RecordRow lease = RecordRow.Of(new LeaseGranted(stored, 30), at);
            Assert.StartsWith("held for 30 min from ", lease.Detail, StringComparison.Ordinal);
            Assert.Equal("lease " + TypedId.Format(stored), lease.Key);

            PlanId plan = PlanId.New(ids);
            RecordRow submitted = RecordRow.Of(new GoalPlanSubmitted(GoalId.New(ids), plan, OperationId.New(ids), Sha256Digest.Compute("p"u8)), at);
            Assert.Equal(("Plan submitted", "waiting for the owner's answer"), (submitted.Heading, submitted.Detail));

            Assert.Equal(("review required", "x", "512 bytes", "1.5 MiB"), (RecordRow.Words("ReviewRequired"), RecordRow.Words("X"), RecordRow.Size(512), RecordRow.Size(1_572_864)));
            Assert.EndsWith(". 07:05", check.AccessibleName.Replace(check.Time, "07:05", StringComparison.Ordinal), StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
