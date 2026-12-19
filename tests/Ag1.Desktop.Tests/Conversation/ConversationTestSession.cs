using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;

namespace Ag1.Desktop.Tests.Conversation;

internal static class ConversationTestSession
{
    /// <summary>The longest any one step may take; a step that hangs fails the test instead of the run.</summary>
    internal static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The longest a whole test may take, its teardown included: a test that hangs is failed and reported, and the run
    /// goes on (a mutant that hung the teardown of the turn it left running showed the need).
    /// </summary>
    internal const int TestTimeoutMs = 120_000;

    /// <summary>Completes once <paramref name="holds"/> is true, checked under the UI lock after every post (InlineUi.UntilAsync).</summary>
    internal static Task SeenAsync(Func<bool> holds) => InlineUi.UntilAsync(holds, TestContext.Current.CancellationToken);

    internal static TurnViewModel? Shown(ConversationViewModel conversation, TurnId turn) =>
        conversation.Transcript.Turns.FirstOrDefault(shown => string.Equals(shown.TurnId, TypedId.Format(turn), StringComparison.Ordinal));

    internal static string? StatusOf(ConversationViewModel conversation, TurnId turn) =>
        Shown(conversation, turn)?.Blocks.OfType<StatusBlock>().FirstOrDefault()?.AutomationName;

    internal static IReadOnlyList<WorkRow> RowsOf(ConversationViewModel conversation, TurnId turn) =>
        [.. Shown(conversation, turn)?.Blocks.OfType<WorkBlock>().FirstOrDefault()?.Rows ?? []];

    internal static Envelope Event(string method, object body) => new(EnvelopeKind.Event, 0, method, IpcBody.Encode(body));

    internal static TurnViewModel Turn(ConversationViewModel conversation, TurnId turn) =>
        conversation.Transcript.Turns.Single(shown => string.Equals(shown.TurnId, TypedId.Format(turn), StringComparison.Ordinal));

    internal static IReadOnlyList<WorkRow> Rows(ConversationViewModel conversation, TurnId turn) =>
        [.. Turn(conversation, turn).Blocks.OfType<WorkBlock>().Single().Rows];

    internal static string Status(ConversationViewModel conversation, TurnId turn) =>
        Turn(conversation, turn).Blocks.OfType<StatusBlock>().Single().AutomationName;

    internal static int Statuses(ConversationViewModel conversation, TurnId turn) =>
        Turn(conversation, turn).Blocks.OfType<StatusBlock>().Count();

    /// <summary>
    /// Selects the session and waits for its conversation's first read (2026-12-11). That read, merged with no open turn, replaces the
    /// turns and takes the live figures away, so events a test fed before it came back were lost on a loaded machine: the decode speed
    /// read (False, "") and a live tool call's turn had no rows. The test's events now come after it, as a live turn's do.
    /// </summary>
    internal static async Task<ConversationViewModel> SelectAsync(ShellViewModel shell, SessionInfoBody session)
    {
        string id = TypedId.Format(session.SessionId);
        shell.SelectedSession = shell.Sessions.Single(row => string.Equals(row.SessionId, id, StringComparison.Ordinal));
        ConversationViewModel conversation = shell.Conversation!;
        await InlineUi.UntilAsync(conversation, static view => view.IsRead, TestContext.Current.CancellationToken);
        return conversation;
    }

    internal static async Task<ShellViewModel> ShellAsync(HostBench bench)
    {
        var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken).WaitAsync(Bound, TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(shell, static view => view.Sessions.Count > 0, TestContext.Current.CancellationToken);
        return shell;
    }

    internal static async Task<(TestClient Owner, SessionInfoBody Session, string Root)> SessionAsync(HostBench bench, string transcript)
    {
        string root = bench.NewDirectory();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        return (owner, await owner.CreateSessionAsync(workspace.WorkspaceId, transcript), root);
    }
}
