using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Models → Working memory against a scripted Host: each model's mode as <c>context.mode.read</c> holds it, one plain line on each
/// choice's trade (never a percentage), a choice saved at once for the model and applied from the next message, an exact ceiling under
/// Advanced saved as the field is left, a change pushed by the Host followed, and refusals and a window that is not the owner's.
/// </summary>
public sealed class WorkingMemoryPageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (MemoryViewModel Page, SampleSettingsCalls Host) Make(bool owner = true)
    {
        var host = new SampleSettingsCalls(owner);
        BehaviourSamples.Install(host);
        return (new MemoryViewModel(host, new InlineUi()), host);
    }

    [Fact]
    public async Task Each_model_shows_its_working_memory_with_the_Hosts_one_line_on_why_else_the_trade()
    {
        (MemoryViewModel page, SampleSettingsCalls host) = Make();

        await page.LoadAsync(Ct);

        Assert.True(page.IsReady);
        Assert.Equal(["claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5", "local"], page.Models.Select(static row => row.Id), StringComparer.Ordinal);
        Assert.Contains((ContextMethods.ModeRead, (object)new ContextModeReadBody("claude-opus-5-5")), host.Sent);
        MemoryRow opus = page.Models[0];
        // The Host's own sentence (context.mode.read's Reason, 2026-12-03): a session's reason for a model, Auto's start for one with none.
        Assert.Equal((MemoryWords.Roomy, 3, "Kept at 180K: this session reads its files back often."), (opus.Mode, opus.ChoiceIndex, opus.Trade));
        Assert.Equal((MemoryWords.Auto, 0), (page.Models[1].Mode, page.Models[1].ChoiceIndex));
        Assert.Equal("Starts at 120K for this model and adjusts as each session shows what it needs.", page.Models[1].Trade);
        MemoryRow local = page.Models[3];
        Assert.Equal((true, -1, "48,000", true), (local.IsFixed, local.ChoiceIndex, local.CeilingText, local.IsAdvancedOpen));
        Assert.Equal("Fixed at 48,000 tokens, as set under Advanced.", local.Trade);
        Assert.Equal("Runs on this PC", local.Line);
        Assert.All(page.Models, static row => Assert.DoesNotContain("%", row.Trade, StringComparison.Ordinal));
        Assert.Equal("Fastest and cheapest. Keeps less in view, so the model reads back more.", MemoryWords.Trade(MemoryWords.Lean, null));
    }

    [Fact]
    public async Task A_choice_is_saved_for_the_model_at_once_and_applies_from_the_next_message()
    {
        (MemoryViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        MemoryRow sonnet = page.Models[1];

        Assert.True(await page.ChooseAsync(sonnet, MemoryWords.Lean, Ct));

        Assert.Contains((ContextMethods.ModeSet, (object)new ContextModeSetBody(MemoryWords.Lean, Profile: "claude-sonnet-5-5")), host.Sent);
        Assert.Equal((MemoryWords.Lean, 1), (sonnet.Mode, sonnet.ChoiceIndex));
        Assert.Equal("Saved. It applies from the next message.", page.Note);

        int sent = host.Sent.Count;
        Assert.True(await page.ChooseAsync(sonnet, MemoryWords.Lean, Ct));
        Assert.Equal(sent, host.Sent.Count);
    }

    [Fact]
    public async Task An_exact_ceiling_is_saved_as_the_field_is_left_and_an_emptied_field_goes_back_to_Auto()
    {
        (MemoryViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        MemoryRow haiku = page.Models[2];

        haiku.CeilingText = "64 000";
        Assert.True(await page.WriteCeilingAsync(haiku, Ct));
        Assert.Contains((ContextMethods.ModeSet, (object)new ContextModeSetBody(MemoryWords.Fixed, 64_000, "claude-haiku-5-5")), host.Sent);
        Assert.Equal((true, 64_000, "64,000"), (haiku.IsFixed, haiku.Ceiling, haiku.CeilingText));

        int sent = host.Sent.Count;
        haiku.CeilingText = "64,000";
        Assert.True(await page.WriteCeilingAsync(haiku, Ct));
        Assert.Equal(sent, host.Sent.Count);

        haiku.CeilingText = "100";
        Assert.False(await page.WriteCeilingAsync(haiku, Ct));
        Assert.Equal("A ceiling is 4,096 to 10,000,000 tokens.", page.Note);
        haiku.CeilingText = "lots";
        Assert.False(await page.WriteCeilingAsync(haiku, Ct));
        Assert.StartsWith("Type the ceiling as a whole number of tokens", page.Note, StringComparison.Ordinal);
        Assert.Equal(sent, host.Sent.Count);

        haiku.CeilingText = string.Empty;
        Assert.True(await page.WriteCeilingAsync(haiku, Ct));
        Assert.Contains((ContextMethods.ModeSet, (object)new ContextModeSetBody(MemoryWords.Auto, Profile: "claude-haiku-5-5")), host.Sent);
        Assert.Equal((MemoryWords.Auto, 0), (haiku.Mode, haiku.ChoiceIndex));

        sent = host.Sent.Count;
        Assert.True(await page.WriteCeilingAsync(page.Models[1], Ct));
        Assert.Equal(sent, host.Sent.Count);
    }

    [Fact]
    public async Task A_change_the_Host_pushes_is_followed_and_a_refusal_keeps_the_Hosts_mode()
    {
        (MemoryViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);

        page.OnEvent(new Envelope(EnvelopeKind.Event, 0, ContextMethods.ModeChanged, IpcBody.Encode(new ContextModeBody(MemoryWords.Balanced, "model", Profile: "claude-haiku-5-5"))));
        page.OnEvent(new Envelope(EnvelopeKind.Event, 0, ContextMethods.ModeChanged, IpcBody.Encode(new ContextModeBody(MemoryWords.Lean, "session", SessionId: Ag1.Domain.Ids.SessionId.FromValue(7)))));
        Assert.Equal((MemoryWords.Balanced, MemoryWords.Auto), (page.Models[2].Mode, page.Models[1].Mode));

        _ = host.Refuse(ContextMethods.ModeSet, "Only the owner may change the working memory");
        Assert.False(await page.ChooseAsync(page.Models[1], MemoryWords.Roomy, Ct));
        Assert.Equal((MemoryWords.Auto, "Only the owner may change the working memory."), (page.Models[1].Mode, page.Note));
    }

    [Fact]
    public async Task Without_models_the_page_is_empty_and_a_window_that_is_not_the_owners_sends_nothing()
    {
        var host = new SampleSettingsCalls();
        BehaviourSamples.Install(host);
        _ = host.On<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, _ => new ModelListBody([]));
        var empty = new MemoryViewModel(host, new InlineUi());
        await empty.LoadAsync(Ct);
        Assert.True(empty.IsEmpty);

        (MemoryViewModel page, SampleSettingsCalls watched) = Make(owner: false);
        await page.LoadAsync(Ct);
        Assert.False(page.CanChange);
        Assert.False(await page.ChooseAsync(page.Models[1], MemoryWords.Lean, Ct));
        page.Models[1].CeilingText = "64000";
        Assert.False(await page.WriteCeilingAsync(page.Models[1], Ct));
        Assert.DoesNotContain(watched.Sent, static sent => string.Equals(sent.Method, ContextMethods.ModeSet, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_project_instructions_switch_shows_the_Hosts_setting_and_saves_a_change_for_every_session_at_once()
    {
        (MemoryViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);

        Assert.Equal((true, true), (page.HasInstructions, page.Instructions));
        Assert.Contains("AGENTS.md", MemoryViewModel.InstructionsLine, StringComparison.Ordinal);
        Assert.True(await page.SetInstructionsAsync(on: false, Ct));

        Assert.Contains((AgentMethods.Set, (object)new SessionSettingsSetBody(Instructions: false)), host.Sent);
        Assert.False(page.Instructions);
        Assert.Equal("Saved. It applies from the next message.", page.Note);

        // The Host's word for every session is followed; one for a single session is not this page's.
        page.OnEvent(new Envelope(EnvelopeKind.Event, 0, AgentMethods.Changed, IpcBody.Encode(new SessionSettingsBody(4, 4))));
        Assert.True(page.Instructions);
        page.OnEvent(new Envelope(EnvelopeKind.Event, 0, AgentMethods.Changed, IpcBody.Encode(new SessionSettingsBody(4, 4, SessionId: Domain.Ids.SessionId.Parse("ses_0000000000000000000000000000000a"), Instructions: false))));
        Assert.True(page.Instructions);
    }

    [Fact]
    public async Task A_window_that_is_not_the_owners_cannot_change_the_project_instructions()
    {
        (MemoryViewModel page, SampleSettingsCalls host) = Make(owner: false);
        await page.LoadAsync(Ct);
        int sent = host.Sent.Count;

        Assert.False(await page.SetInstructionsAsync(on: false, Ct));

        Assert.Equal(sent, host.Sent.Count);
        Assert.True(page.Instructions);
    }
}
