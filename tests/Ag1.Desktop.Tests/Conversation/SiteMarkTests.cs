using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The live site icons of web steps (2026-12-03, the part the owner loves), on the presentation's side: each site's icon asked of the
/// Host once and at most four at a time, a letter until it arrives; the running step's sites in the order the Host contacts them;
/// a step's line showing three marks and <c>+N</c>, its group's line the sites of all its steps. The Host is a stand-in that answers
/// <c>site.icon</c> when the test says.
/// </summary>
public sealed class SiteMarkTests
{
    private static readonly string Pixels = Convert.ToBase64String(new byte[SourceItem.IconSize * SourceItem.IconSize * 4]);

    [Fact]
    public void Each_site_s_icon_is_asked_once_and_replaces_its_letter_when_it_arrives()
    {
        var host = new IconHost();
        var marks = new SiteMarks(host.AskAsync, new InlineUi());
        int changes = 0;
        marks.Changed += (_, _) => changes++;

        SourceItem before = marks.Site("https://docs.example.org/a", "A", "docs.example.org");
        SourceItem again = marks.Site("https://docs.example.org/b", "B", "docs.example.org");
        host.Answer("docs.example.org", Pixels);
        SourceItem after = marks.Site("https://docs.example.org/a", "A", "docs.example.org");

        Assert.Equal((false, "D", false), (before.HasIcon, before.Initial, again.HasIcon));
        Assert.True(after.HasIcon);
        Assert.Equal(["docs.example.org"], host.Asked, StringComparer.Ordinal);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void At_most_four_icons_are_asked_at_once_and_one_that_never_comes_keeps_its_letter()
    {
        var host = new IconHost();
        var marks = new SiteMarks(host.AskAsync, new InlineUi());
        string[] sites = ["a.example", "b.example", "c.example", "d.example", "e.example", "f.example"];

        foreach (string site in sites)
        {
            _ = marks.Site("https://" + site + "/", site, site);
        }

        Assert.Equal(sites[..4], host.Asked, StringComparer.Ordinal);
        host.Answer("a.example", null);
        host.Fail("b.example");
        Assert.Equal(sites, host.Asked, StringComparer.Ordinal);
        Assert.False(marks.Site("https://a.example/", "a", "a.example").HasIcon);
        Assert.False(marks.Site("https://b.example/", "b", "b.example").HasIcon);
    }

    [Fact]
    public void A_running_web_step_shows_its_sites_as_they_are_contacted_and_a_new_step_lets_them_go()
    {
        var host = new IconHost();
        var marks = new SiteMarks(host.AskAsync, new InlineUi());
        WorkRow row = Row(marks);

        row.Show(new LiveToolItem("web_fetch", "started", "https://news.example.org/qwen"), DateTimeOffset.UnixEpoch);
        Assert.Empty(row.Marks);
        marks.Contact("news.example.org", WebSiteStates.Reading);
        Assert.Equal([("news.example.org", WebSiteStates.Reading, true)], row.Marks.Select(static mark => (mark.Site.Host, mark.State, mark.Busy)));
        marks.Contact("news.example.org", WebSiteStates.Read);
        marks.Contact("blocked.example.net", WebSiteStates.Failed);
        host.Answer("news.example.org", Pixels);

        Assert.Equal(
            [("news.example.org", WebSiteStates.Read, true), ("blocked.example.net", WebSiteStates.Failed, false)],
            row.Marks.Select(static mark => (mark.Site.Host, mark.State, mark.Site.HasIcon)));
        Assert.True(row.Marks[1].Failed);
        marks.Started();
        Assert.Empty(row.Marks);
    }

    [Fact]
    public void A_finished_search_shows_its_pages_sites_once_each_three_marks_and_the_rest_as_a_count()
    {
        var host = new IconHost();
        var marks = new SiteMarks(host.AskAsync, new InlineUi());
        WorkRow row = Row(marks);
        SourceItem[] pages =
        [
            Page("https://www.rust-lang.org/learn"), Page("https://rust-lang.org/tools"), Page("https://doc.rust-lang.org/book"),
            Page("https://blog.example.net/a"), Page("https://news.example.org/b"), Page("https://forum.example.com/c"),
        ];

        row.Show(new ToolCallItem("t1", "c1", "web_search", "rust ownership", "{}", "done", null, pages), DateTimeOffset.UnixEpoch, 1);
        host.Answer("doc.rust-lang.org", Pixels);

        Assert.Equal(["www.rust-lang.org", "doc.rust-lang.org", "blog.example.net", "news.example.org", "forum.example.com"], row.Marks.Select(static mark => mark.Site.Host), StringComparer.Ordinal);
        Assert.Equal("+2", row.MarksMore);
        Assert.True(row.Marks[1].Site.HasIcon);
        Assert.True(row.Sources.Single(static page => page.Host is "doc.rust-lang.org").HasIcon);
        Assert.All(row.Marks, static mark => Assert.Equal(WebSiteStates.Read, mark.State));
    }

    [Fact]
    public void Another_step_has_no_marks_and_a_group_s_line_gathers_the_sites_of_all_its_web_steps()
    {
        var host = new IconHost();
        var marks = new SiteMarks(host.AskAsync, new InlineUi());
        var results = new CallResults(null!, new InlineUi(), Ag1.Domain.Ids.SessionId.Parse("ses_0000000000000000000000000000000c")) { Sites = marks };
        var block = new WorkBlock("t1", "work", 1);
        WorkRow search = block.Row(0, "a");
        WorkRow read = block.Row(1, "b");
        WorkRow edit = block.Row(2, "c");
        foreach (WorkRow row in (WorkRow[])[search, read, edit])
        {
            row.Results = results;
        }

        search.Show(new ToolCallItem("t1", "c1", "web_search", "qwen", "{}", "done", null, [Page("https://a.example/1"), Page("https://b.example/2")]), DateTimeOffset.UnixEpoch, 1);
        read.Show(new ToolCallItem("t1", "c2", "web_fetch", "https://b.example/2", "{}", "done", null, [Page("https://b.example/2")]), DateTimeOffset.UnixEpoch, 1);
        edit.Show(new ToolCallItem("t1", "c3", "edit", "NOTES.md", "{}", "done", null), DateTimeOffset.UnixEpoch, 1);
        block.Keep(3);

        Assert.Empty(edit.Marks);
        Assert.Equal(["a.example", "b.example"], block.Marks.Select(static mark => mark.Site.Host), StringComparer.Ordinal);
        Assert.Equal(string.Empty, block.MarksMore);
    }

    private static SourceItem Page(string address) => SourceItem.From(address, address, new Uri(address).Host, null);

    private static WorkRow Row(SiteMarks marks)
    {
        var row = new WorkBlock("t1", "work", 1).Row(0, "row");
        row.Results = new CallResults(null!, new InlineUi(), Ag1.Domain.Ids.SessionId.Parse("ses_0000000000000000000000000000000c")) { Sites = marks };
        return row;
    }

    /// <summary>The Host's <c>site.icon</c> as test data: each ask waits until the test answers it, or fails it.</summary>
    private sealed class IconHost
    {
        private readonly Dictionary<string, TaskCompletionSource<string?>> _asks = new(StringComparer.Ordinal);
        private readonly List<string> _asked = [];

        public IReadOnlyList<string> Asked => _asked;

        public Task<string?> AskAsync(string host, CancellationToken cancellationToken)
        {
            _asked.Add(host);
            var ask = new TaskCompletionSource<string?>();
            _asks[host] = ask;
            return ask.Task.WaitAsync(cancellationToken);
        }

        public void Answer(string host, string? icon) => _asks[host].SetResult(icon);

        public void Fail(string host) => _asks[host].SetException(new HostCallException("AG1-TXT-001", "A site is named by its public host name."));
    }
}
