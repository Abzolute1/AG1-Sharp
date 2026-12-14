using Ag1.Contracts.Tools;
using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The pages a web call drew on, as the desktop shows them (plan revision 76, design notes C21). The
/// sources here are test data in the shapes the Host sends.
/// </summary>
public sealed class WebSourceTests
{
    private static readonly string Pixels = Convert.ToBase64String(new byte[SourceItem.IconSize * SourceItem.IconSize * 4]);

    [Fact]
    public void A_source_shows_its_host_without_www_its_initial_and_its_icon_only_when_the_pixels_are_whole()
    {
        SourceItem whole = SourceItem.From("https://www.rust-lang.org/learn", "Learn Rust", "www.rust-lang.org", Pixels);
        SourceItem cut = SourceItem.From("https://e.example/", "e.example", "e.example", Convert.ToBase64String(new byte[100]));
        SourceItem junk = SourceItem.From("javascript:alert(1)", string.Empty, "1password.com", "not base64!");

        Assert.Equal(("rust-lang.org", "R", true, true, "Learn Rust, rust-lang.org"), (whole.ShownHost, whole.Initial, whole.HasIcon, whole.CanOpen, whole.AccessibleName));
        Assert.Equal((false, "e.example"), (cut.HasIcon, cut.AccessibleName));
        Assert.Equal(("1", false, false), (junk.Initial, junk.HasIcon, junk.CanOpen));
        Assert.Equal(("1 source", "4 sources"), (SourceItem.Count(1), SourceItem.Count(4)));
    }

    [Theory]
    [InlineData("web_search", "rust ownership", "Searching the web for rust ownership…", "Searched the web for rust ownership")]
    [InlineData("web_fetch", "https://www.example.org/docs/retry/", "Reading example.org/docs/retry…", "Read example.org/docs/retry")]
    [InlineData("web_fetch", "https://example.org/", "Reading example.org…", "Read example.org")]
    public void A_web_call_says_what_it_searched_for_or_which_page_it_read(string tool, string summary, string running, string done)
    {
        Assert.Equal(running, ToolPhrases.Running(tool, summary));
        Assert.Equal(done, ToolPhrases.Done(tool, summary));
    }

    [Fact]
    public void Sources_the_host_sent_become_items_and_none_stay_none()
    {
        Assert.Null(ConversationItems.SourcesOf(null));
        Assert.Null(ConversationItems.SourcesOf([]));
        SourceItem item = Assert.Single(ConversationItems.SourcesOf([new WebPageSource("https://e.example/a", "A", "e.example", Pixels)])!);
        Assert.Equal(("https://e.example/a", true), (item.Address, item.HasIcon));
    }
}
