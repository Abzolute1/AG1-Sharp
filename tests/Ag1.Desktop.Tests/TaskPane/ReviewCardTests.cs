using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Approvals;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Presentation.TaskPane;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.Tests.TaskPane;

/// <summary>
/// The goal's review in the desktop (plan revision 84, design notes C29) against a real Host: the card shows
/// what <c>review.read</c> gives, and Accept or Return only sends <c>goal.review</c>; the Host asks in the approval desk, and only an
/// answer read whole and approved there changes the goal.
/// </summary>
public sealed class ReviewCardTests
{
    private const int TestTimeoutMs = 120_000;

    [Fact(Timeout = TestTimeoutMs)]
    public async Task A_goal_in_review_shows_its_card_a_denied_return_changes_nothing_and_an_approved_accept_completes_it()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "complete", """{"summary":"Tidied the notes.","evidence":[]}""")), ModelScript.Say("Waiting.")));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes"));
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(shell, static view => view.Sessions.Count > 0, TestContext.Current.CancellationToken);
        shell.SelectedSession = shell.Sessions.Single(row => string.Equals(row.SessionId, TypedId.Format(session.SessionId), StringComparison.Ordinal));
        ReviewCard card = shell.TaskPane!.Review;
        await InlineUi.UntilAsync(card, () => ui.Read(() => card.IsWaiting && card.CanDecide), TestContext.Current.CancellationToken);

        Assert.Equal(("Tidy the notes", "Tidied the notes.", true), ui.Read(() => (card.Objective, card.Summary, card.HasSummary)));
        Assert.Equal(["no verifier: nothing checked the work"], ui.Read(() => card.Reasons.ToArray()));
        Assert.Equal(["none"], ui.Read(() => card.ChangedPaths.ToArray()));
        Assert.StartsWith("Accept or return the goal.", card.Explanation, StringComparison.Ordinal);

        // Return, denied in the dialog: nothing changes.
        Task returning = card.DecideAsync(accept: false, TestContext.Current.CancellationToken);
        ApprovalViewModel asked = await AskedAsync(shell, ui);
        Assert.Equal((ApprovalSubjects.GoalReview, "Confirm your review of the goal?"), (asked.Request.Subject, asked.Heading));
        Assert.False(ui.Read(() => card.CanDecide));
        await shell.Approvals.DenyAsync(TestContext.Current.CancellationToken);
        await returning;
        Assert.StartsWith("Nothing changed: ", ui.Read(() => card.Note), StringComparison.Ordinal);
        Assert.True(ui.Read(() => card.IsWaiting));

        // Accept, read whole and approved: the goal is completed, and the card goes once the Host says so.
        Task accepting = card.DecideAsync(accept: true, TestContext.Current.CancellationToken);
        ApprovalViewModel confirm = await AskedAsync(shell, ui);
        ui.Read(() =>
        {
            confirm.Viewed(0, 1_000_000, [.. confirm.Fields.Select(static field => ((double)field.Index * 10, (double)field.Index * 10 + 5))]);
            return true;
        });
        await shell.Approvals.ApproveAsync(TestContext.Current.CancellationToken);
        await accepting;
        Assert.Equal("Accepted: the goal is completed.", ui.Read(() => card.Note));
        await InlineUi.UntilAsync(card, () => ui.Read(() => !card.IsWaiting), TestContext.Current.CancellationToken);
    }

    private static async Task<ApprovalViewModel> AskedAsync(ShellViewModel shell, InlineUi ui)
    {
        await InlineUi.UntilAsync(shell.Approvals, () => ui.Read(() => shell.Approvals.Current is not null), TestContext.Current.CancellationToken);
        return ui.Read(() => shell.Approvals.Current!);
    }
}
