using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The journal's banner (audit J1, J4; v11, stage C), from what <c>host.status</c> says: nothing while the journal writes; "Saving is
/// paused. Retrying." while it recovers; the Host's own words while it is read-only, with the repair command exactly as the Host
/// wrote it. The status bodies are test data in the Host's own wording.
/// </summary>
public sealed class JournalBannerTests
{
    private const string Folder = @"C:\Users\Someone\AppData\Local\AG1Sharp\journal";

    [Fact]
    public void A_journal_that_writes_shows_no_banner_and_one_that_recovers_says_saving_is_paused()
    {
        Assert.Null(JournalBanner.Of(null));
        Assert.Null(JournalBanner.Of(Status(state: null, detail: null)));

        JournalBanner recovering = JournalBanner.Of(Status(HostJournalStates.Recovering, "The journal could not be opened again (IOException: The disk is full.)."))!;

        Assert.Equal(("Saving is paused. Retrying.", false, false), (recovering.Headline, recovering.IsReadOnly, recovering.HasRepair));
        Assert.Contains("The disk is full", recovering.AccessibleName, StringComparison.Ordinal);
    }

    [Fact]
    public void A_read_only_journal_says_the_Hosts_first_sentence_and_offers_the_exact_repair_command()
    {
        string detail = "The journal is read-only: your history can be read, but nothing new can be saved. AG1-JRN-011: The hash chain is broken at event 2. "
            + "To repair it, stop AG1 Sharp and run: ag1s-journal salvage \"" + Folder + "\". It keeps the damaged file and rebuilds the journal from its events up to the first damaged one.";

        JournalBanner banner = JournalBanner.Of(Status(HostJournalStates.ReadOnly, detail))!;

        Assert.Equal("The journal is read-only: your history can be read, but nothing new can be saved.", banner.Headline);
        Assert.Equal("ag1s-journal salvage \"" + Folder + "\"", banner.Command);
        Assert.True(banner.HasRepair && banner.IsReadOnly);
        Assert.Equal(detail, banner.Detail);
        Assert.Equal("AG1-JRN-011: The hash chain is broken at event 2.", banner.Reason);
        Assert.Equal("Stop AG1 Sharp, then run:", banner.Before);
        Assert.Equal("It keeps the damaged file and rebuilds the journal from its events up to the first damaged one.", banner.After);
    }

    [Fact]
    public void A_read_only_journal_without_a_command_offers_no_repair_and_one_without_words_still_says_what_holds()
    {
        JournalBanner newer = JournalBanner.Of(Status(HostJournalStates.ReadOnly, "The journal is read-only: your history can be read, but nothing new can be saved. A newer AG1 Sharp wrote it: install that version again to go on writing."))!;
        JournalBanner bare = JournalBanner.Of(Status(HostJournalStates.ReadOnly, detail: null))!;

        Assert.False(newer.HasRepair);
        Assert.Equal("The journal is read-only: nothing new can be saved.", bare.Headline);
        Assert.Null(JournalBanner.CommandOf("Nothing to run here."));
        Assert.Equal("ag1s-journal salvage \"D:\\a b\\journal\"", JournalBanner.CommandOf("run: ag1s-journal salvage \"D:\\a b\\journal\". It keeps."));
    }

    private static HostStatusBody Status(string? state, string? detail) =>
        new("test", 1, IpcProtocol.OwnerRole, 1, 1, 0, Offline: true, JournalState: state, JournalCode: state is null ? null : "AG1-JRN-023", JournalDetail: detail);
}
