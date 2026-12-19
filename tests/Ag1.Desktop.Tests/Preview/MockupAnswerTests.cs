using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Preview;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Preview;

namespace Ag1.Desktop.Tests.Preview;

/// <summary>
/// The owner's answer to a mockup (the owner's request of 2026-12-10): the board's sendPrompt, Approve and Ask for changes, each in one exact
/// shape and within bounds, and nothing else, said for the message box of the session whose board it is and only by the session's board of
/// mockups; an approval's words; a message about a mockup's version beginning with its name and version, the reference never a file; and
/// sendPrompt filling the box without losing what the owner wrote.
/// </summary>
public sealed class MockupAnswerTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000a");
    private const string Origin = "http://127.0.0.1:50123";
    private static readonly string Folder = BoardLayouts.MockupsFolderOf(Session);
    private static readonly string Board = Origin + "/" + Folder + "/";

    private const string State = """
        {"type":"state","view":{"x":0,"y":0,"zoom":1},"selected":null,"frames":[
          {"file":"home.html","x":0,"y":0,"width":960,"height":600,"sized":false,"title":"Home page","loaded":true,"version":2,"versions":3},
          {"file":"card.html","x":1000,"y":0,"width":640,"height":480,"sized":false,"title":"card","loaded":true,"version":1,"versions":1}]}
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(PreviewDesk Desk, List<MockupSaidEventArgs> Said, List<PickedEventArgs> Picked)> DeskAsync(bool mockups = true)
    {
        var desk = new PreviewDesk(new InlineUi());
        var browser = new FakeBrowser();
        desk.Show(browser);
        string board = mockups ? Board : Origin + "/.ag1s/board/mockups/";
        string folder = mockups ? Folder : "mockups";
        browser.Loading = _ =>
        {
            desk.Said("{\"type\":\"ready\",\"folder\":\"" + folder + "\"}");
            desk.Said(State);
        };
        PreviewRequestBody open = mockups
            ? new("m1", Session, PreviewActions.Mockup, board, Origin, Name: PreviewActions.MockupsTarget, TimeoutMs: 20_000, Key: "k3y", Board: folder, Frame: "home.html", Version: 2)
            : new("o1", Session, PreviewActions.Open, board, Origin, Name: "mockups/", TimeoutMs: 20_000, Key: "k3y", Board: folder);
        _ = await desk.RunAsync(open, Ct);
        var said = new List<MockupSaidEventArgs>();
        var picked = new List<PickedEventArgs>();
        desk.Mockup.Said += (_, one) => said.Add(one);
        desk.Picked += (_, one) => picked.Add(one);
        return (desk, said, picked);
    }

    [Fact]
    public async Task Approve_says_only_the_name_and_version_the_owner_looked_at_never_the_models_title()
    {
        (PreviewDesk desk, List<MockupSaidEventArgs> said, _) = await DeskAsync();

        desk.Said("""{"type":"approve","file":"home.html","version":1}""");
        desk.Said("""{"type":"approve","file":"card.html","version":1}""");

        Assert.Equal([MockupSaidKind.Approve, MockupSaidKind.Approve], said.Select(static one => one.Kind));
        Assert.Equal(["Approved: mockup home, version 1.", "Approved: mockup card, version 1."], said.Select(static one => one.Text), StringComparer.Ordinal);
        Assert.DoesNotContain(said, static one => one.Text!.Contains("Home page", StringComparison.Ordinal));
        Assert.All(said, static one => Assert.Equal(Session.ToString(), one.SessionId));
    }

    [Theory]
    [InlineData(false, true, false, false, true)]
    [InlineData(true, true, false, false, false)]
    [InlineData(false, false, false, false, false)]
    [InlineData(false, true, true, false, false)]
    [InlineData(false, true, false, true, false)]
    [InlineData(false, true, true, true, false)]
    public void An_approval_is_sent_at_once_only_as_Enter_would_send_its_words_alone_never_past_an_armed_Plan_or_Goal(bool busy, bool hasModel, bool plan, bool goal, bool atOnce) =>
        Assert.Equal(atOnce, MockupWords.ApprovalSentAtOnce(busy, hasModel, plan, goal));

    [Fact]
    public async Task Ask_for_changes_and_a_click_name_the_mockup_and_version_and_a_click_on_the_board_names_none()
    {
        (PreviewDesk desk, List<MockupSaidEventArgs> said, List<PickedEventArgs> picked) = await DeskAsync();

        desk.Said("""{"type":"ask","file":"home.html","version":3}""");
        desk.Said("""{"type":"pick","file":"home.html"}""");
        desk.Said("""{"type":"pick","file":null}""");

        Assert.Empty(picked);
        Assert.Equal([MockupSaidKind.Ask, MockupSaidKind.Point, MockupSaidKind.Point], said.Select(static one => one.Kind));
        Assert.Equal(new MockupReference("home", 3, "Home page"), said[0].Reference);
        Assert.Equal(new MockupReference("home", 2, "Home page"), said[1].Reference);
        Assert.Null(said[2].Reference);
    }

    [Fact]
    public async Task A_mockups_send_prompt_reaches_the_message_box_as_its_words()
    {
        (PreviewDesk desk, List<MockupSaidEventArgs> said, _) = await DeskAsync();

        desk.Said("""{"type":"prompt","file":"card.html","text":"Use the blue variant"}""");

        MockupSaidEventArgs one = Assert.Single(said);
        Assert.Equal((MockupSaidKind.Prompt, "Use the blue variant"), (one.Kind, one.Text));
    }

    [Theory]
    [InlineData("""{"type":"prompt","file":"card.html","text":"   "}""")]
    [InlineData("""{"type":"prompt","file":"card.html","text":7}""")]
    [InlineData("""{"type":"prompt","file":"card.html"}""")]
    [InlineData("""{"type":"prompt","file":"card.html","text":"x","send":true}""")]
    [InlineData("""{"type":"prompt","file":"../x.html","text":"x"}""")]
    [InlineData("""{"type":"approve","file":"home.html"}""")]
    [InlineData("""{"type":"approve","file":"home.html","version":0}""")]
    [InlineData("""{"type":"approve","file":"home.html","version":31}""")]
    [InlineData("""{"type":"approve","file":"home.html","version":"1"}""")]
    [InlineData("""{"type":"ask","file":"home.html","version":1,"text":"x"}""")]
    [InlineData("""{"type":"send","text":"x"}""")]
    [InlineData("""{"ag1s":"prompt","text":"x"}""")]
    public void A_message_out_of_its_shape_or_bounds_is_none(string json) => Assert.Null(BoardMessages.Parse(json));

    [Fact]
    public void A_prompt_of_five_hundred_characters_is_taken_and_one_more_is_not()
    {
        Assert.IsType<BoardPrompt>(BoardMessages.Parse("{\"type\":\"prompt\",\"file\":\"a.html\",\"text\":\"" + new string('x', 500) + "\"}"));
        Assert.Null(BoardMessages.Parse("{\"type\":\"prompt\",\"file\":\"a.html\",\"text\":\"" + new string('x', 501) + "\"}"));
    }

    [Fact]
    public async Task A_folders_board_says_nothing_of_mockups_and_its_click_still_attaches_the_file()
    {
        (PreviewDesk desk, List<MockupSaidEventArgs> said, List<PickedEventArgs> picked) = await DeskAsync(mockups: false);

        desk.Said("""{"type":"prompt","file":"card.html","text":"Use the blue variant"}""");
        desk.Said("""{"type":"approve","file":"home.html","version":1}""");
        desk.Said("""{"type":"ask","file":"home.html","version":1}""");
        desk.Said("""{"type":"pick","file":"home.html"}""");

        Assert.Empty(said);
        Assert.Equal("mockups/home.html", Assert.Single(picked).Path);
    }

    [Theory]
    [InlineData("", null, "Make it blue", "Make it blue")]
    [InlineData("  ", null, "Make it blue", "Make it blue")]
    [InlineData("Make it red", "Make it red", "Make it blue", "Make it blue")]
    [InlineData("I think", null, "Make it blue", "I think\nMake it blue")]
    [InlineData("Make it red, and", "Make it red", "Make it blue", "Make it red, and\nMake it blue")]
    [InlineData("Line\n", null, "Make it blue", "Line\nMake it blue")]
    public void Send_prompt_replaces_its_own_words_and_keeps_the_owners(string current, string? last, string text, string expected) =>
        Assert.Equal(expected, MockupWords.Composed(current, last, text));

    [Fact]
    public void A_failed_send_restores_the_reference_in_the_next_prompt_and_respects_a_new_selection()
    {
        var attachments = new Attachments();
        attachments.Refer(new MockupReference("home", 2, "Home page"));
        AttachedFile[] snapshot = [.. attachments.Items];
        _ = attachments.Take();
        attachments.Restore(snapshot);
        Assert.Equal("About mockup home (version 2):\nChange it.", attachments.MessageWith("Change it."));

        _ = attachments.Take();
        attachments.Refer(new MockupReference("card", 3, "Card"));
        attachments.Restore(snapshot);
        Assert.Single(attachments.Items);
        Assert.Equal("About mockup card (version 3):\nChange it.", attachments.MessageWith("Change it."));
    }

    [Fact]
    public void A_message_about_a_mockup_begins_with_its_name_and_version_and_the_reference_is_never_a_file()
    {
        var attachments = new Attachments();
        _ = attachments.Paste("a long paste", "C:/pasted.txt");
        attachments.Refer(new MockupReference("home", 1, "Home page"));
        attachments.Refer(new MockupReference("home", 2, "Home page"));

        Assert.Equal(["Mockup home, version 2", "Pasted text"], attachments.Items.Select(static item => item.Name), StringComparer.Ordinal);
        Assert.False(attachments.HasFiles);
        Assert.Equal("About mockup home (version 2):\nMake the header smaller.\n\na long paste", attachments.MessageWith("Make the header smaller."));
        Assert.Equal("Mockup home, version 2, Home page", attachments.Items[0].AccessibleName);
        Assert.Null(attachments.Take());
        Assert.Empty(attachments.Items);
        Assert.Null(attachments.Referred);
        Assert.Equal("Plain.", attachments.MessageWith("Plain."));

        attachments.Refer(new MockupReference("card", 1, "card"));
        attachments.Refer(null);
        Assert.Empty(attachments.Items);
        attachments.Refer(new MockupReference("card", 1, "card"));
        attachments.Remove(attachments.Items[0]);
        Assert.Equal("Plain.", attachments.MessageWith("Plain."));
    }
}
