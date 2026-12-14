using Ag1.Contracts.Events;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.Web;

/// <summary>
/// <c>web_fetch</c>'s limits through a real Host (P7.6 AC-7.07, <c>Web.Fetch.*</c>; plan revision 120,
/// design notes C19): the body is cut at 1,000,000 bytes and the cut is recorded; a site that never answers is
/// given 30 s in all, then the call ends. The redirect cap, binary refusal and HTML to text are the tool host's tests
/// (<c>ToolHost.Tests.Tools.Web.WebToolTests</c>, <c>HtmlReadingTests</c>).
/// </summary>
public sealed class WebFetchLimitTests
{
    /// <summary>Contract 6's body cap, <c>WebFetchTool.MaxPageBytes</c> in the tool host.</summary>
    private const long MaxPageBytes = 1_000_000;

    [Fact]
    public async Task A_body_past_the_cap_is_cut_at_a_million_bytes_and_the_cut_is_recorded()
    {
        await using var server = new LoopbackHttpServer { Response = LoopbackHttpServer.Ok(new string('a', 1_200_000), "Content-Type: text/plain; charset=utf-8") };
        (HostComposition composition, _, _) = WebBench.Compose(server, [("big.example.org", (string[])[EgressBench.Public])]);
        await using HostBench bench = await HostBench.StartAsync(composition: composition);
        IReadOnlyList<EventPayload> events = await WebBench.FetchAsync(bench, "https://big.example.org/page");

        EgressCompleted page = Assert.Single(events.OfType<EgressCompleted>(), static completed => completed.RequestSeq == 1);
        Assert.Equal((200, MaxPageBytes, true), (page.Status, page.ResponseBytes, page.Truncated));
        Assert.Single(events.OfType<OpSucceeded>(), succeeded => WebBench.FetchOperations(events).Contains(succeeded.OperationId));
    }

    [Fact]
    public async Task A_site_that_never_answers_ends_the_call_at_its_time_limit()
    {
        var never = new TaskCompletionSource();
        await using var server = new LoopbackHttpServer { HoldAnswer = never.Task };
        (HostComposition composition, _, _) = WebBench.Compose(server, [("slow.example.org", (string[])[EgressBench.Public])]);
        await using HostBench bench = await HostBench.StartAsync(composition: composition);
        long started = TimeProvider.System.GetTimestamp();
        Task<long> asked = server.RequestRead.Task.ContinueWith(static _ => TimeProvider.System.GetTimestamp(), TaskScheduler.Default);
        IReadOnlyList<EventPayload> events = await WebBench.FetchAsync(bench, "https://slow.example.org/page");
        long ended = TimeProvider.System.GetTimestamp();
        never.SetResult();

        // Contract 6's 30 s, told apart from the 45 s web_fetch had before C19, with room for a loaded machine. The limit runs from
        // before the request, so the whole call takes at least 30 s; from the request on, it ends within 40 s, which a 45 s limit
        // could not. The grant, the session and the container's start before the request are not counted against the limit: under
        // the full suite's load they took more than 14 s (seen 2026-12-03: 54 s and 59 s in all, 34 s alone).
        Assert.InRange(TimeProvider.System.GetElapsedTime(started, ended).TotalSeconds, 29.5, double.MaxValue);
        Assert.InRange(TimeProvider.System.GetElapsedTime(await asked, ended).TotalSeconds, 0, 40.0);

        // The request was sent and never answered; the call failed rather than read a page.
        Assert.StartsWith("GET /page ", Assert.Single(server.Requests), StringComparison.Ordinal);
        Assert.Empty(events.OfType<EgressCompleted>());
        Assert.DoesNotContain(events.OfType<OpSucceeded>(), succeeded => WebBench.FetchOperations(events).Contains(succeeded.OperationId));
        Assert.Single(WebBench.FetchOperations(events));
        Assert.True(events.OfType<OpFailed>().Any(failed => WebBench.FetchOperations(events).Contains(failed.OperationId)) || events.OfType<OpCancelled>().Any(cancelled => WebBench.FetchOperations(events).Contains(cancelled.OperationId)), "the fetch neither failed nor was cancelled");
    }
}
