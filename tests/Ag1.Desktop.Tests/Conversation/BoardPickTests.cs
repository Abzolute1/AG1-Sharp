using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The file the owner points at on the mockup board, named in the message box (plan revision 184, row D-P8-107): a click names it as an
/// attached file is shown; another frame takes its place, in the same place in the row; a click on the empty board takes it out; the owner
/// can take it out; sending carries it and clears it; pointing at it again, as each move or resize of a frame would, never adds it twice;
/// and a file the owner attached by hand is never taken out by the board. Paths are test data.
/// </summary>
public sealed class BoardPickTests
{
    private const string Folder = @"C:\Users\Owner\site";

    private static (string Path, long Bytes, bool IsText, bool IsImage) Mockup(string name) => (Folder + @"\mockups\" + name, 900, true, false);

    [Fact]
    public void A_click_names_the_file_another_takes_its_place_and_a_click_on_the_empty_board_takes_it_out()
    {
        var attached = new Attachments();
        attached.Add([(Folder + @"\notes.md", 10, true, false)], Folder, chat: false);

        attached.Pick(Mockup("home.html"), Folder, chat: false);
        Assert.Equal(["notes.md", "mockups/home.html"], attached.Items.Select(static file => file.Sent), StringComparer.Ordinal);
        Assert.Equal("home.html", attached.Picked?.Name);

        attached.Add([(Folder + @"\todo.md", 10, true, false)], Folder, chat: false);
        attached.Pick(Mockup("phone.html"), Folder, chat: false);
        Assert.Equal(["notes.md", "mockups/phone.html", "todo.md"], attached.Items.Select(static file => file.Sent), StringComparer.Ordinal);

        attached.Pick(null, Folder, chat: false);
        Assert.Equal(["notes.md", "todo.md"], attached.Items.Select(static file => file.Sent), StringComparer.Ordinal);
        Assert.Null(attached.Picked);
    }

    [Fact]
    public void Pointing_again_at_the_same_file_never_piles_up_and_a_file_attached_by_hand_stays()
    {
        var attached = new Attachments();

        for (int moved = 0; moved < 5; moved++)
        {
            attached.Pick(Mockup("home.html"), Folder, chat: false);
        }

        Assert.Single(attached.Items);
        attached.Add([Mockup("phone.html")], Folder, chat: false);
        attached.Pick(Mockup("phone.html"), Folder, chat: false);
        attached.Pick(null, Folder, chat: false);

        Assert.Equal(["mockups/phone.html"], attached.Items.Select(static file => file.Sent), StringComparer.Ordinal);
    }

    [Fact]
    public void The_owner_can_take_it_out_and_sending_carries_it_and_clears_it()
    {
        var attached = new Attachments();
        attached.Pick(Mockup("home.html"), Folder, chat: false);
        attached.Remove(attached.Items[0]);
        Assert.Equal((0, (Ag1.Desktop.Presentation.Conversation.AttachedFile?)null), (attached.Items.Count, attached.Picked));

        attached.Pick(Mockup("home.html"), Folder, chat: false);
        IReadOnlyList<string>? sent = attached.Take();

        Assert.Equal(["mockups/home.html"], sent);
        Assert.Equal((0, (Ag1.Desktop.Presentation.Conversation.AttachedFile?)null), (attached.Items.Count, attached.Picked));
        attached.Pick(Mockup("home.html"), Folder, chat: false);
        Assert.Single(attached.Items);
    }
}
