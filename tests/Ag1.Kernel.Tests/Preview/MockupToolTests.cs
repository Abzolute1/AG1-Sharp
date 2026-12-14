using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Preview;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Preview;

/// <summary>
/// <c>mockup</c> in a session (the owner's request of 2026-12-10): offered exactly when <c>preview</c> is; run unasked at every level,
/// read-only included, since it changes nothing of the workspace; never a taint, since what it shows is the model's own; its arguments
/// reach the Host as one order; the Host's words come back as its result, with the name, version and size for the conversation's card; and a
/// refusal of the Host, such as a cap, is a plain failure the model can act on.
/// </summary>
public sealed class MockupToolTests
{
    private const string Home = """{"name":"home","html":"<h1>Home</h1>","title":"Home page","width":800}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_desktop_pane_the_session_is_offered_neither_preview_nor_mockup()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "mockup", Home)), ModelScript.Say("Done."));
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("draw it", Ct);

        Assert.DoesNotContain(bench.Model.Requests[0].Tools, static tool => tool.Name is "mockup" or "preview");
        Assert.True(Assert.Single(bench.Model.Requests[1].ToolResults()).IsError);
    }

    [Theory]
    [InlineData(SessionMode.Interactive)]
    [InlineData(SessionMode.Standard)]
    [InlineData(SessionMode.FullAccess)]
    [InlineData(SessionMode.ReadOnly)]
    public async Task With_a_pane_a_mockup_is_shown_unasked_in_every_level_and_taints_nothing(SessionMode mode)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "mockup", Home)), ModelScript.Say("Done."));
        var preview = new ScriptedPreview
        {
            Mockup = static order => new MockupShown($"Showed mockup {order.Name} version 1. It loaded with no script errors.\nThe user sees it now and answers in their next message: stop here and let them choose.", 1, 800, 600, Shown: true, []),
        };
        bench.Preview = preview;
        await bench.SetModeAsync(mode);
        bench.Presenter.Deny();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("draw it", Ct);

        Assert.Contains(bench.Model.Requests[0].Tools, static tool => tool.Name is "mockup");
        Assert.Contains(bench.Model.Requests[0].Tools, static tool => tool.Name is "preview");
        Assert.Empty(bench.Presenter.Shown);
        Assert.Equal(new MockupOrder("home", "<h1>Home</h1>", "Home page", 800, null), Assert.Single(preview.Mockups));
        Assert.Empty(preview.Orders);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<SessionTainted>());
        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.False(result.IsError);
        Assert.Contains("Showed mockup home version 1", result.Content, StringComparison.Ordinal);
        Assert.Contains("answers in their next message", result.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refusal_of_the_host_is_a_plain_failure_the_model_reads()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "mockup", Home)), ModelScript.Say("Done."));
        bench.Preview = new ScriptedPreview
        {
            Mockup = static _ => throw new ToolException(ErrorCodes.PreviewRefused, "The mockup home already has 30 versions, the most one keeps, so this one was not shown. Show it under a new name, such as home-2."),
        };
        SessionActor session = await bench.StartSessionAsync();

        TurnResult outcome = await session.PromptAsync("draw it", Ct);

        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.True(result.IsError);
        Assert.Contains("such as home-2", result.Content, StringComparison.Ordinal);
        Assert.Equal(TurnOutcome.EndTurn, outcome.Outcome);
    }

    /// <summary>Dev run of 2026-12-10: "Settings — compact" was refused, and the model had to send the call again.</summary>
    [Fact]
    public async Task A_name_in_words_reaches_the_host_as_its_slug_with_the_words_as_its_title()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "mockup", """{"name":"Settings — compact","html":"<h1>Settings</h1>"}""")),
            ModelScript.Say("Done."));
        var preview = new ScriptedPreview();
        bench.Preview = preview;
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("draw it", Ct);

        Assert.Equal(new MockupOrder("settings-compact", "<h1>Settings</h1>", "Settings — compact", null, null), Assert.Single(preview.Mockups));
        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.False(result.IsError);
        Assert.Contains("Showed mockup settings-compact version 1", result.Content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"name":"—","html":"<p/>"}""")]
    [InlineData("""{"name":"設定","html":"<p/>"}""")]
    [InlineData("""{"name":"","html":"<p/>"}""")]
    [InlineData("""{"name":"home","html":"   "}""")]
    [InlineData("""{"name":"home","html":"<p/>","width":50}""")]
    [InlineData("""{"name":"home"}""")]
    public async Task Arguments_out_of_bounds_never_reach_the_host(string arguments)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "mockup", arguments)), ModelScript.Say("Done."));
        var preview = new ScriptedPreview();
        bench.Preview = preview;
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("draw it", Ct);

        Assert.True(Assert.Single(bench.Model.Requests[1].ToolResults()).IsError);
        Assert.Empty(preview.Mockups);
    }
}
