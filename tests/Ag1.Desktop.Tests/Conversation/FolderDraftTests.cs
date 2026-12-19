using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Tests.Conversation;

public sealed class FolderDraftTests
{
    [Fact]
    public void A_deliberate_folder_change_moves_the_latest_words_and_pastes_once()
    {
        var drafts = new ComposerDrafts();
        _ = drafts.SwitchTo("origin", string.Empty);
        Attachments original = drafts.FilesFor("origin");
        original.Paste("large clipboard text", @"C:\paste\one.txt");
        _ = drafts.SwitchTo(null, "latest edit during approval");
        string current = drafts.SwitchTo("destination", string.Empty);
        Assert.True(drafts.HasStoredDraft("origin"));
        Assert.Equal("latest edit during approval", drafts.MoveToFolder("origin", "destination", current));
        Assert.Equal("large clipboard text", Assert.Single(drafts.FilesFor("destination").PastedItems).Pasted);
        Assert.False(drafts.HasStoredDraft("origin"));
        Assert.Empty(original.PastedItems);
        Assert.Empty(drafts.SwitchTo("origin", "latest edit during approval"));
    }

    [Fact]
    public void A_late_folder_reply_cannot_replace_another_draft_or_displace_a_newer_selection()
    {
        var drafts = new ComposerDrafts();
        _ = drafts.SwitchTo("destination", string.Empty);
        _ = drafts.SwitchTo("origin", "keep this");
        string current = drafts.SwitchTo("destination", "original");
        Assert.Null(drafts.MoveToFolder("origin", "destination", current));
        _ = drafts.SwitchTo("another", current);
        Assert.Null(drafts.MoveToFolder("origin", "destination", string.Empty));
        Assert.Equal("original", drafts.SwitchTo("origin", string.Empty));
        Assert.Equal("keep this", drafts.SwitchTo("destination", "original"));
        drafts.FilesFor("destination").Paste("an existing paste", @"C:\paste\old.txt");
        Assert.Null(drafts.MoveToFolder("origin", "destination", string.Empty));
        Assert.True(drafts.HasStoredDraft("origin"));
    }

    [Fact]
    public void Only_the_exact_files_accepted_by_the_new_folder_leave_the_previous_draft()
    {
        var drafts = new ComposerDrafts();
        _ = drafts.SwitchTo("first", string.Empty);
        Attachments first = drafts.FilesFor("first");
        first.Add([(@"C:\first\notes.txt", 40L, true), (@"C:\first\inside\keep.txt", 42L, true)], @"C:\first", chat: false);
        AttachedFile[] offered = [.. first.Items];
        Assert.Equal(2, offered.Length);
        _ = drafts.SwitchTo("next", "words");
        Assert.Equal("words", drafts.MoveToFolder("first", "next", string.Empty));
        Attachments next = drafts.FilesFor("next");
        next.Add([(@"C:\first\inside\notes.txt", 20L, true), (@"C:\first\inside\keep.txt", 42L, true)], @"C:\first\inside", chat: false);
        drafts.ConfirmMovedFiles("first", "next", offered);
        Assert.Equal(@"C:\first\notes.txt", Assert.Single(first.Items).FullPath);
        Assert.Equal(2, next.Items.Count);
    }
}
