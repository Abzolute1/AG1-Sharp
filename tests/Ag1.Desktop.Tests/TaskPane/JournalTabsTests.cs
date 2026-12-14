using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Presentation.TaskPane;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.Tests.TaskPane;

/// <summary>
/// The Context and History tabs (plan revision 79, design notes C24): the session's stream read as the
/// CLI reads it and kept by the subscription, against a real Host; and each row's words, from values written here as test
/// data.
/// </summary>
public sealed class JournalTabsTests
{
    private const int TestTimeoutMs = 120_000;

    [Fact(Timeout = TestTimeoutMs)]
    public async Task The_tabs_read_the_sessions_stream_and_grow_as_its_events_arrive()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("One."), ModelScript.Say("Two.")));
        await owner.PromptAsync(session.SessionId, "First.");
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(shell, static view => view.Sessions.Count > 0, TestContext.Current.CancellationToken);
        shell.SelectedSession = shell.Sessions.Single(row => string.Equals(row.SessionId, TypedId.Format(session.SessionId), StringComparison.Ordinal));
        JournalViewModel journal = shell.TaskPane!.Journal;

        await journal.LoadAsync(TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(shell, _ => ui.Read(() => journal.Requests.Count == 1 && !journal.IsReading), TestContext.Current.CancellationToken);
        (ContextRow first, HistoryRow[] events) = ui.Read(() => (journal.Requests[0], journal.Events.ToArray()));
        Assert.True(first.IsRecorded);
        Assert.Contains(events, static row => string.Equals(row.Words, "Turn started", StringComparison.Ordinal));
        Assert.Equal(events.Select(static row => row.Seq).Order(), events.Select(static row => row.Seq));
        Assert.Equal("Session created", events[0].Words);
        Assert.DoesNotContain(events, static row => row.Words is "Workspace granted" or "Journal epoch opened");

        await owner.PromptAsync(session.SessionId, "Second.");
        // The second turn's end is recorded after its request: both are waited for, never assumed in order (the full run at
        // 806869e met the request before the end; design notes C0).
        await InlineUi.UntilAsync(shell, _ => ui.Read(() => journal.Requests.Count == 2 && journal.Events.Count(static row => string.Equals(row.Words, "Turn ended", StringComparison.Ordinal)) == 2), TestContext.Current.CancellationToken);
        Assert.Equal(2, ui.Read(() => journal.Events.Count(static row => string.Equals(row.Words, "Turn started", StringComparison.Ordinal))));
    }

    [Fact]
    public void A_request_row_says_its_tokens_budget_rungs_cache_and_rebase()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var report = new CompileReport(Sha256Digest.Compute("k"u8), 12_400, 8_200, 16_000, 12_000, 3_000, 2, 0, 400, 7_800, 0, 5, Rebase: false, new RungCounts(3, 0, 1, 0, 0, 0, 0));
            var compiled = new ContextCompiled(TurnId.Parse("trn_0000000000000000000000000000001a"), 3, Sha256Digest.Compute("r"u8), new ContextStats(10, 1, 2, 3, 8_200), report);
            ContextRow row = ContextRow.Of(compiled, cached: 6_000, rebase: "pressure");

            Assert.Equal(("12,400 → 8,200 tokens", "T 16,000 · L 12,000 · F 3,000 · headroom 7,800", "3 result stubs · 1 thinking dropped · 6,000 cached"), (row.Tokens, row.Budget, row.Detail));
            Assert.Equal((0.5125, true, "Rebase: pressure"), (row.Fill, row.IsRebase, row.RebaseWords));
            Assert.StartsWith("Request trn_…001a / 3. 12,400 → 8,200 tokens.", row.AccessibleName, StringComparison.Ordinal);

            ContextRow plain = ContextRow.Of(compiled with { Compile = report with { AtRung = new RungCounts(0, 0, 0, 0, 0, 0, 0), Rebase = true } }, cached: null, rebase: null);
            Assert.Equal(("Nothing reduced", "Rebase: rebase"), (plain.Detail, plain.RebaseWords));

            ContextRow old = ContextRow.Of(compiled with { Compile = null }, null, null);
            Assert.Equal((false, "Statistics not recorded: compiled before journal schema 4", 0.0, string.Empty), (old.IsRecorded, old.Tokens, old.Fill, old.Budget));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Theory]
    [InlineData("turn.model_requested", "Turn model requested")]
    [InlineData("context.compiled", "Context compiled")]
    [InlineData("", "")]
    public void An_events_type_is_said_in_words(string type, string words) => Assert.Equal(words, JournalViewModel.TypeWords(type));

    [Fact]
    public void A_rebases_reason_is_said_in_words()
    {
        Assert.Equal(("pressure", "configuration changed", "resumed"), (JournalViewModel.ReasonWords(RebaseReason.Pressure), JournalViewModel.ReasonWords(RebaseReason.ConfigurationChanged), JournalViewModel.ReasonWords(RebaseReason.Resumed)));
        var row = new HistoryRow(1234, new DateTimeOffset(2026, 11, 22, 7, 5, 9, TimeSpan.Zero), "Turn started");
        Assert.EndsWith(", Turn started. Open in Advanced", row.AccessibleName, StringComparison.Ordinal);
    }
}
