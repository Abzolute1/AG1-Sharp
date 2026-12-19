using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Preview.Board;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.Preview;

/// <summary>
/// The mockup board's logic in the Host (design spec P9.0b, plan revision 177): what a mockup's head says of its size and title, where
/// a new frame goes, which reserved address names what, which layouts may be kept, and how a layout is kept for a workspace and folder.
/// </summary>
public sealed class BoardLogicTests
{
    [Theory]
    [InlineData("""<html><head><meta name="ag1s-frame" content="width=390,height=844"><title>Phone</title>""", false, 390, 844, "Phone")]
    [InlineData("""<meta content='height=600; width=1024px' name='AG1S-FRAME'><title> Tablet  &lt;draft&gt; </title>""", false, 1024, 600, "Tablet <draft>")]
    [InlineData("""<meta name="ag1s-frame" content="width=20,height=844"><title>Too narrow</title>""", false, 1280, 800, "Too narrow")]
    [InlineData("""<meta name="ag1s-frame" content="width=99999,height=844">""", false, 1280, 800, "")]
    [InlineData("""<meta name="viewport" content="width=390"><h1>No size</h1>""", false, 1280, 800, "")]
    [InlineData("""<svg width="320px" height="200" xmlns="http://www.w3.org/2000/svg"><title>Icon</title></svg>""", true, 320, 200, "Icon")]
    [InlineData("""<?xml version="1.0"?><svg viewBox="0,0,800,600"></svg>""", true, 800, 600, "")]
    [InlineData("""<svg width="100%" height="100%" viewBox="0 0 1440 900"></svg>""", true, 1440, 900, "")]
    [InlineData("""<svg width="320" height="200"></svg>""", false, 1280, 800, "")]
    public void A_mockups_head_says_its_size_and_title_within_bounds(string head, bool svg, int width, int height, string title) =>
        Assert.Equal(new MockupHead(width, height, title), MockupHead.Of(Encoding.UTF8.GetBytes(head), svg));

    [Fact]
    public void Only_the_first_bytes_of_a_file_are_read_for_its_head()
    {
        string late = new string(' ', MockupHead.MostBytes) + """<meta name="ag1s-frame" content="width=390,height=844"><title>Late</title>""";

        Assert.Equal(MockupHead.Default, MockupHead.Of(Encoding.UTF8.GetBytes(late), svg: false));
    }

    [Fact]
    public void A_title_is_one_line_of_plain_text_at_most_its_length()
    {
        MockupHead head = MockupHead.Of(Encoding.UTF8.GetBytes("<title>" + new string('a', 300) + "\u0007\n b</title>"), svg: false);

        Assert.Equal(BoardLayouts.LongestTitle, head.Title.Length);
        Assert.DoesNotContain('\u0007', head.Title);
    }

    [Fact]
    public void New_frames_flow_right_in_a_row_by_their_real_sizes_and_wrap_under_everything()
    {
        IReadOnlyList<BoardBox> places = BoardPlacement.Place([], [(1280, 800), (390, 844), (1280, 800), (1280, 800), (1280, 800)]);

        Assert.Equal(new BoardBox(0, 0, 1280, 800), places[0]);
        Assert.Equal(new BoardBox(1280 + BoardPlacement.Gap, 0, 390, 844), places[1]);

        // The third would make the row wider than a row grows: it starts a new one under everything, by the tallest frame above it, with
        // the wider space between rows that leaves room for the labels.
        double second = 844 + BoardPlacement.RowGap;
        Assert.True(BoardPlacement.RowGap > BoardPlacement.Gap);
        Assert.True(1280 + 390 + (2 * BoardPlacement.Gap) + 1280 > BoardPlacement.RowWidth);
        Assert.Equal(new BoardBox(0, second, 1280, 800), places[2]);
        Assert.Equal(new BoardBox(1280 + BoardPlacement.Gap, second, 1280, 800), places[3]);
        Assert.Equal(new BoardBox(0, second + 800 + BoardPlacement.RowGap, 1280, 800), places[4]);
        Assert.All(places, box => Assert.DoesNotContain(places, other => !other.Equals(box) && box.Crowds(other, 0)));
    }

    [Fact]
    public void A_new_frame_never_lands_on_one_the_owner_moved_and_moves_none()
    {
        // The owner dragged a frame to where the next place in the row would be.
        BoardBox[] placed = [new(0, 0, 1280, 800), new(1376, 100, 1280, 800)];

        IReadOnlyList<BoardBox> places = BoardPlacement.Place(placed, [(390, 844), (1280, 800)]);

        Assert.All(places, box => Assert.DoesNotContain(placed, one => box.Crowds(one, 0)));
        Assert.False(places[0].Crowds(places[1], 0));
    }

    [Theory]
    [InlineData("/.ag1s/board.js", nameof(BoardRoute.Script), null, null)]
    [InlineData("/.ag1s/board.svg", nameof(BoardRoute.Icon), null, null)]
    [InlineData("/.ag1s/board.css?x#y", nameof(BoardRoute.Style), null, null)]
    [InlineData("/.ag1s/board/mockups/", nameof(BoardRoute.Page), "mockups", null)]
    [InlineData("/.ag1s/board/design/phone%20screens/", nameof(BoardRoute.Page), "design/phone screens", null)]
    [InlineData("/.ag1s/list/mockups/", nameof(BoardRoute.List), "mockups", null)]
    [InlineData("/.ag1s/list/mockups/?after=42", nameof(BoardRoute.List), "mockups", 42L)]
    [InlineData("/.ag1s/list/mockups/?after=", nameof(BoardRoute.None), null, null)]
    [InlineData("/.ag1s/board/", nameof(BoardRoute.None), null, null)]
    [InlineData("/.ag1s/elsewhere", nameof(BoardRoute.None), null, null)]
    public void A_reserved_address_names_one_thing_or_nothing(string target, string route, string? folder, long? after) =>
        Assert.Equal(new BoardAddress(Enum.Parse<BoardRoute>(route), folder, after), BoardAddress.Of(target));

    [Theory]
    [InlineData("/mockups/home.html")]
    [InlineData("/ag1s/board.js")]
    [InlineData("//.ag1s/board.js")]
    [InlineData("/.ag1sx/board.js")]
    public void An_address_outside_the_reserved_prefix_is_a_files(string target) =>
        Assert.Null(BoardAddress.Of(target));

    [Fact]
    public void A_folders_board_and_list_addresses_are_escaped()
    {
        Assert.Equal("/.ag1s/board/design/phone%20screens/", BoardAddress.PageOf("design/phone screens"));
        Assert.Equal("/.ag1s/list/mockups/", BoardAddress.ListOf("mockups"));
    }

    [Fact]
    public void Only_a_layout_in_bounds_may_be_kept()
    {
        BoardFrameBody frame = new("home.html", 0, 0);

        Assert.Null(BoardLayouts.Problem(new BoardLayoutBody([frame, new BoardFrameBody("phone.svg", 500, 0, 390, 844)], new BoardViewBody(10, -10, 1))));
        Assert.NotNull(BoardLayouts.Problem(new BoardLayoutBody([frame], new BoardViewBody(0, 0, 0.01))));
        Assert.NotNull(BoardLayouts.Problem(new BoardLayoutBody([frame], new BoardViewBody(double.NaN, 0, 1))));
        Assert.NotNull(BoardLayouts.Problem(new BoardLayoutBody([frame, frame with { File = "HOME.html" }])));
        Assert.NotNull(BoardLayouts.Problem(new BoardLayoutBody([frame with { File = "notes.txt" }])));
        Assert.NotNull(BoardLayouts.Problem(new BoardLayoutBody([frame with { File = "sub/home.html" }])));
        Assert.NotNull(BoardLayouts.Problem(new BoardLayoutBody([frame with { File = ".home.html" }])));
        Assert.NotNull(BoardLayouts.Problem(new BoardLayoutBody([frame with { X = 2e6 }])));
        Assert.NotNull(BoardLayouts.Problem(new BoardLayoutBody([frame with { Width = 390 }])));
        Assert.NotNull(BoardLayouts.Problem(new BoardLayoutBody([frame with { Width = 50, Height = 50 }])));
        Assert.NotNull(BoardLayouts.Problem(new BoardLayoutBody([.. Enumerable.Range(0, 201).Select(static i => new BoardFrameBody($"m{i}.html", i, 0))])));
        Assert.NotNull(BoardLayouts.Problem(null));
    }

    [Fact]
    public void A_layout_is_kept_by_workspace_and_folder_and_found_again()
    {
        string data = TestManifest.CreateFolder("ag1s-boards-");
        try
        {
            WorkspaceId workspace = WorkspaceId.Parse("wsp_0000000000000000000000000000000a");
            WorkspaceId other = WorkspaceId.Parse("wsp_0000000000000000000000000000000b");
            var layout = new BoardLayoutBody([new BoardFrameBody("home.html", 0, 0), new BoardFrameBody("phone.html", 1376, 0, 390, 844)], new BoardViewBody(-40, 12.5, 0.33));

            new PreviewBoardMemory(data).Save(workspace, "mockups", layout);
            BoardLayoutBody? found = new PreviewBoardMemory(data).Load(workspace, "MOCKUPS");

            Assert.NotNull(found);
            Assert.Equal(layout.View, found.View);
            Assert.Equal(layout.Frames, found.Frames);
            Assert.Null(new PreviewBoardMemory(data).Load(other, "mockups"));
            Assert.Null(new PreviewBoardMemory(data).Load(workspace, "design"));
            Assert.Single(Directory.GetFiles(Path.Combine(data, PreviewBoardMemory.FolderName)));
            Assert.Throws<ArgumentException>(() => new PreviewBoardMemory(data).Save(workspace, "mockups", layout with { View = new BoardViewBody(0, 0, 99) }));
        }
        finally
        {
            TestManifest.DeleteFolder(data);
        }
    }

    [Fact]
    public void A_kept_file_that_is_broken_or_out_of_bounds_is_as_if_there_were_none()
    {
        string data = TestManifest.CreateFolder("ag1s-boards-");
        try
        {
            WorkspaceId workspace = WorkspaceId.Parse("wsp_0000000000000000000000000000000a");
            var memory = new PreviewBoardMemory(data);
            memory.Save(workspace, "mockups", new BoardLayoutBody([]));
            string file = Directory.GetFiles(Path.Combine(data, PreviewBoardMemory.FolderName)).Single();

            File.WriteAllText(file, "{ not json");
            BoardLayoutBody? broken = memory.Load(workspace, "mockups");
            File.WriteAllText(file, """{"view":{"x":0,"y":0,"zoom":50},"frames":[]}""");
            BoardLayoutBody? outOfBounds = memory.Load(workspace, "mockups");

            Assert.Null(broken);
            Assert.Null(outOfBounds);
        }
        finally
        {
            TestManifest.DeleteFolder(data);
        }
    }
}
