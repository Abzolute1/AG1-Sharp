using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Approvals;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;

namespace Ag1.Desktop.Tests.Approvals;

/// <summary>
/// The answers' words and the access levels of 2026-12-03: the full-rights question answers Run once, Allow for this session or Don't
/// run; a web fetch Allow once or Don't fetch, never for a site for the session (Standard has no site question since the owner's word of
/// 2026-12-03); anything else Approve or Deny; and the menu
/// offers the Host's three levels in the owner's words, Full access confirmed once. Requests are test data.
/// </summary>
public sealed class AnswerWordsTests
{
    [Fact]
    public void The_full_rights_question_runs_once_for_the_session_or_not_at_all()
    {
        Assert.Equal(("Run once", "Allow for this session", "Don't run"), ApprovalWords.Answers(Request("shell", AskReason.FullRights)));
        Assert.Contains("full rights", ApprovalWords.Why(AskReason.FullRights), StringComparison.Ordinal);
    }

    [Fact]
    public void A_web_fetch_is_allowed_once_or_not_fetched_and_never_offers_its_site_for_the_session()
    {
        Assert.Equal(("Allow once", string.Empty, "Don't fetch"), ApprovalWords.Answers(Request("web_fetch", AskReason.ModeRequiresApproval)));
        Assert.Equal(("Allow once", string.Empty, "Don't fetch"), ApprovalWords.Answers(Request("web_fetch", AskReason.TaintedEgress)));
    }

    [Fact]
    public void Any_other_request_is_approved_or_denied_with_nothing_for_the_session()
    {
        Assert.Equal(("Approve", string.Empty, "Deny"), ApprovalWords.Answers(Request("edit", AskReason.ModeRequiresApproval)));
    }

    [Fact]
    public void The_menu_offers_the_Hosts_three_levels_in_the_owners_words_and_Full_access_is_confirmed_once()
    {
        IReadOnlyList<AccessLevel> levels = AccessLevel.For(["standard", "full-access", "locked-down"]);

        // In the order Settings lists them (the polish pass of 2026-12-03): Standard, the default, first.
        Assert.Equal(["standard", "full-access", "locked-down", "plan", "goal"], levels.Select(static level => level.Key), StringComparer.Ordinal);
        Assert.Equal("Works freely in this folder and on the web; asks before running with your rights", levels[0].Description);
        Assert.Equal("Runs as you and never asks, except posting as you", levels[1].Description);
        Assert.Equal([false, true, false, false, false], levels.Select(static level => level.NeedsConfirmation));
        Assert.Equal("Commands may run with your own rights, outside the sandbox. Everything is still recorded and can be stopped.", AccessLevel.FullAccessWarning);
    }

    private static ApprovalRequestedBody Request(string tool, AskReason reason) => new(
        ApprovalId.Parse("apr_0000000000000000000000000000000a"),
        Sha256Digest.Compute("x"u8),
        tool,
        ToolEffect.Execute,
        [new ApprovalFieldBody("Command", "dotnet test")],
        [reason],
        new DateTimeOffset(2026, 12, 3, 23, 0, 0, TimeSpan.Zero),
        Tainted: false,
        Tier: ContainmentTier.Write);
}
