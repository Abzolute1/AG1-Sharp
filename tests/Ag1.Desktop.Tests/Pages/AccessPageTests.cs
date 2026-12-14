using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Policy;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Access against a scripted Host: the levels the Host offers, each with its one line; a choice asked of the Host, which confirms it in
/// the approval sheet, and the level shown always the Host's answer; Full access confirmed in place first; the folders and toolchains read
/// only; refusals and a window that is not the owner's said plainly.
/// </summary>
public sealed class AccessPageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (AccessViewModel Page, SampleSettingsCalls Host) Make(bool owner = true, IReadOnlyList<string>? modes = null)
    {
        var host = new SampleSettingsCalls(owner);
        AccessSamples.Install(host);
        return (modes is null ? new AccessViewModel(host, new InlineUi()) : new AccessViewModel(host, new InlineUi(), modes), host);
    }

    [Fact]
    public async Task The_page_offers_the_Hosts_levels_with_their_lines_and_lists_the_folders_and_toolchains()
    {
        (AccessViewModel page, _) = Make();

        await page.LoadAsync(Ct);

        Assert.True(page.IsReady);
        // Standard, the default, first; then Full access; then Locked down (the polish pass of 2026-12-03).
        Assert.Equal(["standard", "full-access", "locked-down"], page.Levels.Select(static level => level.Key), StringComparer.Ordinal);
        Assert.Equal([true, false, false], page.Levels.Select(AccessViewModel.IsDefault));
        Assert.Equal(("standard", "Standard"), (page.Mode, page.ModeLabel));
        Assert.All(page.Levels, static level => Assert.False(string.IsNullOrWhiteSpace(level.Description)));
        Assert.Equal([@"C:\Users\Owner\Code\ag1-sharp", @"C:\Users\Owner\Documents\notes"], page.Folders, StringComparer.Ordinal);
        Assert.Equal([@"C:\Program Files\dotnet", @"C:\Program Files\Git"], page.Toolchains, StringComparer.Ordinal);
        Assert.Empty(page.FoldersProblem);
    }

    [Fact]
    public void The_owners_three_levels_show_in_their_order_with_the_decided_lines_once_the_Host_offers_them()
    {
        (AccessViewModel page, _) = Make(modes: ["locked-down", "standard", "full-access"]);

        Assert.Equal(["Locked down", "Standard", "Full access"], page.Levels.Select(static level => level.Label), StringComparer.Ordinal);
        Assert.Equal(
            ["Asks before every change and command", "Works freely in this folder and on the web; asks before running with your rights", "Runs as you and never asks, except posting as you"],
            page.Levels.Select(static level => level.Description),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_choice_is_asked_of_the_Host_and_the_level_shown_is_its_answer()
    {
        (AccessViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);

        await page.ChooseAsync("locked-down", Ct);

        Assert.Contains((UiMethods.PolicySet, (object)new PolicySetBody(Mode: "locked-down")), host.Sent);
        Assert.Equal(("locked-down", "Saved. The level is now Locked down."), (page.Mode, page.Note));
        Assert.False(page.IsBusy);

        _ = host.On<PolicySetBody, PolicyBody>(UiMethods.PolicySet, _ => new PolicyBody(SessionMode.Standard, [], "r3", Voided: 2));
        await page.ChooseAsync("standard", Ct);
        Assert.Equal("Saved. The level is now Standard; 2 waiting requests were withdrawn.", page.Note);

        _ = host.Refuse(UiMethods.PolicySet, "You declined the change in the approval sheet");
        await page.ChooseAsync("locked-down", Ct);
        Assert.Equal(("standard", "Nothing changed. You declined the change in the approval sheet."), (page.Mode, page.Note));
    }

    [Fact]
    public async Task Full_access_is_confirmed_in_place_before_it_is_asked_for_and_can_be_turned_down()
    {
        (AccessViewModel page, SampleSettingsCalls host) = Make(modes: ["locked-down", "standard", "full-access"]);
        await page.LoadAsync(Ct);

        await page.ChooseAsync(AccessViewModel.FullAccess, Ct);
        Assert.True(page.IsConfirming);
        Assert.Equal("Full access", page.Confirming!.Label);
        Assert.Equal("Commands may run with your own rights, outside the sandbox. Everything is still recorded and can be stopped.", AccessViewModel.FullAccessWarning);
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, UiMethods.PolicySet, StringComparison.Ordinal));

        page.Cancel();
        Assert.False(page.IsConfirming);
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, UiMethods.PolicySet, StringComparison.Ordinal));

        await page.ChooseAsync(AccessViewModel.FullAccess, Ct);
        await page.ConfirmAsync(Ct);
        Assert.False(page.IsConfirming);
        Assert.Contains((UiMethods.PolicySet, (object)new PolicySetBody(Mode: AccessViewModel.FullAccess)), host.Sent);
    }

    [Fact]
    public async Task Folders_that_cannot_be_read_are_said_apart_and_a_policy_that_cannot_be_read_fails_the_page()
    {
        var host = new SampleSettingsCalls();
        AccessSamples.Install(host);
        _ = host.Refuse(UiMethods.WorkspaceList, "The journal cannot be read");
        var partly = new AccessViewModel(host, new InlineUi());
        await partly.LoadAsync(Ct);
        Assert.True(partly.IsReady);
        Assert.Equal("The folders could not be read. The journal cannot be read.", partly.FoldersProblem);

        _ = host.Refuse(UiMethods.PolicyGet, "The policy file is damaged");
        var failed = new AccessViewModel(host, new InlineUi());
        await failed.LoadAsync(Ct);
        Assert.Equal((true, "The policy file is damaged."), (failed.IsFailed, failed.Problem));
    }

    [Fact]
    public async Task A_window_that_is_not_the_owners_shows_the_level_and_says_why_it_cannot_change_it()
    {
        (AccessViewModel page, SampleSettingsCalls host) = Make(owner: false);
        await page.LoadAsync(Ct);

        Assert.Equal("standard", page.Mode);
        Assert.False(page.CanChoose);
        Assert.Equal(BehaviourWords.NotOwner, page.Locked);
        await page.ChooseAsync("locked-down", Ct);
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, UiMethods.PolicySet, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Approval_cards_are_small_until_the_owner_chooses_full_and_only_the_owner_may()
    {
        (AccessViewModel page, SampleSettingsCalls host) = Make();
        string? cards = null;
        _ = host
            .On<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, _ => new SessionSettingsBody(4, 4, ApprovalCards: cards))
            .On<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, body => new SessionSettingsBody(4, 4, ApprovalCards: cards = string.Equals(body.ApprovalCards, ApprovalCards.Full, StringComparison.Ordinal) ? ApprovalCards.Full : null));
        await page.LoadAsync(Ct);
        Assert.Equal((true, true), (page.HasCards, page.SmallCards));

        await page.ChooseCardsAsync(small: false, Ct);
        Assert.False(page.SmallCards);
        Assert.Contains((AgentMethods.Set, (object)new SessionSettingsSetBody(ApprovalCards: ApprovalCards.Full)), host.Sent);

        await page.ChooseCardsAsync(small: true, Ct);
        Assert.True(page.SmallCards);

        (AccessViewModel visitor, SampleSettingsCalls other) = Make(owner: false);
        _ = other.On<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, _ => new SessionSettingsBody(4, 4));
        await visitor.LoadAsync(Ct);
        await visitor.ChooseCardsAsync(small: false, Ct);
        Assert.DoesNotContain(other.Sent, static sent => string.Equals(sent.Method, AgentMethods.Set, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refused_approval_cards_choice_says_so_and_tells_the_page_to_show_the_kept_choice_again()
    {
        (AccessViewModel page, SampleSettingsCalls host) = Make();
        _ = host
            .On<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, _ => new SessionSettingsBody(4, 4))
            .Refuse(AgentMethods.Set, "The settings file could not be written");
        await page.LoadAsync(Ct);
        var told = new List<string?>();
        page.PropertyChanged += (_, args) => told.Add(args.PropertyName);

        await page.ChooseCardsAsync(small: false, Ct);

        Assert.True(page.SmallCards);
        Assert.Equal("Nothing changed. The settings file could not be written.", page.Note);
        Assert.Contains(told, static name => string.Equals(name, nameof(AccessViewModel.SmallCards), StringComparison.Ordinal));
    }
}
