using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.TaskPane;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.TaskPane;

/// <summary>
/// The Context section of the session panel (Session-v11; context pass 2B) against a scripted Host: the row's percent and bar, the
/// breakdown by kind with what is kept for the answer and what is free, what is stored and can be read back, a session that has sent
/// nothing, <c>context.updated</c>, and the working-memory choice. The Host's figures are test data.
/// </summary>
public sealed class ContextPanelTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000a");

    [Fact]
    public async Task The_row_and_its_breakdown_say_what_the_last_request_held()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script.Answer(ContextMethods.Read, View(46_100)));
        var panel = new ContextPanel(host.Connection, new InlineUi(), Session);

        await panel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal((true, true, "23%", "23% used", "46.1K / 200K", "380K", "Auto"), (panel.IsKnown, panel.HasSent, panel.Percent, panel.UsedLine, panel.OfWindow, panel.Stored, panel.Mode));
        Assert.Equal(0.2305, panel.Fill, 4);
        Assert.Equal(
            [("Messages", "22.4K", "11.2%"), ("Tool results", "13.8K", "6.9%"), ("Tools", "4.7K", "2.4%"), ("System prompt", "3.1K", "1.6%"), ("MCP tools", "1.2K", "0.6%"), ("Memory", "900", "0.5%"), ("Kept for the answer", "32.8K", "16.4%"), ("Free space", "121K", "60.6%")],
            panel.Kinds.Select(static kind => (kind.Name, kind.Shown, kind.Percent)));
        Assert.Equal("Auto keeps up to 120K in view.", panel.Reason);
        Assert.Contains("14 pieces", panel.StoredWords, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_project_instructions_have_their_own_line_that_names_the_file()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script.Answer(ContextMethods.Read, View(46_100) with { Instructions = 2_000, InstructionsFile = "AGENTS.md" }));
        var panel = new ContextPanel(host.Connection, new InlineUi(), Session);

        await panel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Contains(("Project instructions (AGENTS.md)", "2K"), panel.Kinds.Select(static kind => (kind.Name, kind.Shown)));
    }

    [Fact]
    public async Task A_session_that_has_sent_nothing_says_so_and_shows_no_figures()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script.Answer(ContextMethods.Read, View(0) with { Sent = false, Window = 0 }));
        var panel = new ContextPanel(host.Connection, new InlineUi(), Session);

        await panel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal((true, false, string.Empty, "Nothing sent yet", 0), (panel.IsKnown, panel.HasSent, panel.Percent, panel.UsedLine, panel.Kinds.Count));
    }

    [Fact]
    public async Task Each_request_the_session_compiles_updates_the_section_and_another_sessions_does_not()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script.Answer(ContextMethods.Read, View(46_100)));
        var panel = new ContextPanel(host.Connection, new InlineUi(), Session);
        await panel.LoadAsync(TestContext.Current.CancellationToken);

        panel.OnEvent(new Envelope(EnvelopeKind.Event, 0, ContextMethods.Updated, IpcBody.Encode(View(100_000) with { SessionId = SessionId.Parse("ses_0000000000000000000000000000000f") })));
        Assert.Equal("23%", panel.Percent);
        panel.OnEvent(new Envelope(EnvelopeKind.Event, 0, ContextMethods.Updated, IpcBody.Encode(View(100_000))));
        Assert.Equal(("50%", "100K / 200K"), (panel.Percent, panel.OfWindow));
    }

    [Fact]
    public async Task Choosing_a_working_memory_sets_the_sessions_own_and_says_it_applies_from_the_next_message()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script
            .Answer(ContextMethods.Read, View(46_100))
            .Answer<ContextModeSetBody, ContextModeBody>(ContextMethods.ModeSet, static set => Task.FromResult(new ContextModeBody(set.Mode!, "session", SessionId: set.SessionId))));
        var panel = new ContextPanel(host.Connection, new InlineUi(), Session);

        await panel.ChooseAsync(panel.Choices.Single(static choice => string.Equals(choice.Label, "Lean", StringComparison.Ordinal)), TestContext.Current.CancellationToken);

        ContextModeSetBody sent = Assert.Single(host.Bodies<ContextModeSetBody>(ContextMethods.ModeSet));
        Assert.Equal(("lean", Session, (string?)null), (sent.Mode, sent.SessionId!.Value, sent.Profile));
        Assert.Equal(("Lean", "Applies from the next message."), (panel.Mode, panel.Note));
        Assert.Equal(["Auto", "Lean", "Balanced", "Roomy"], panel.Choices.Select(static choice => choice.Label), StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_choice_the_Host_refuses_is_said_and_changes_nothing()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script.Answer(ContextMethods.Read, View(46_100)));
        var panel = new ContextPanel(host.Connection, new InlineUi(), Session);
        await panel.LoadAsync(TestContext.Current.CancellationToken);

        await panel.ChooseAsync(panel.Choices[3], TestContext.Current.CancellationToken);

        Assert.Equal("Auto", panel.Mode);
        Assert.StartsWith("Not changed: ", panel.Note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(950, "950")]
    [InlineData(46_100, "46.1K")]
    [InlineData(200_000, "200K")]
    [InlineData(1_250_000, "1.3M")]
    public void Tokens_are_said_short(long tokens, string said) => Assert.Equal(said, ContextPanel.Tokens(tokens));

    private static ContextViewBody View(long inView)
    {
        long rest = inView == 0 ? 0 : inView - 22_400 - 13_800 - 4_700 - 3_100 - 1_200 - 900;
        return new ContextViewBody(
            Session, Sent: true, "auto", 120_000, 80_000, "Auto keeps up to 120K in view.",
            SystemPrompt: inView == 0 ? 0 : 3_100, Tools: inView == 0 ? 0 : 4_700, McpTools: inView == 0 ? 0 : 1_200, Memory: inView == 0 ? 0 : 900, WorkingState: 0,
            Messages: inView == 0 ? 0 : 22_400 + rest, ToolResults: inView == 0 ? 0 : 13_800, InView: inView, Window: 200_000, Reserved: 32_800, Free: 200_000 - inView - 32_800, Stored: 380_000, Retrievable: 14);
    }
}
