using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// Design spec §7.6, "The egress list" (revision 8), at the pipe: <c>policy.set</c> puts entries on the list and
/// takes them off, each change its own journal event with the revision it leads to; <c>policy.get</c> returns the
/// list, and has no member for it while it is empty; an entry that is not one changes nothing at all.
/// </summary>
public sealed class PolicyEgressTests
{
    private static readonly PolicyEgressBody Example = new("example.com", 443, "https");
    private static readonly PolicyEgressBody Below = new("*.example.org", 443, "https");

    [Fact]
    public async Task Entries_are_put_on_the_list_and_taken_off_and_each_change_is_journaled()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        PolicyBody before = await GetAsync(owner);

        PolicyBody added = await SetAsync(owner, new PolicySetBody(AddEgress: [Example, Below]));
        PolicyBody again = await SetAsync(owner, new PolicySetBody(AddEgress: [Example]));
        PolicyBody removed = await SetAsync(owner, new PolicySetBody(RemoveEgress: [Example]));

        Assert.Null(before.Egress);
        Assert.Equal([Below, Example], added.Egress);
        Assert.Equal(added.Revision, again.Revision);
        Assert.Equal([Below], removed.Egress);
        Assert.Equal([Below], (await GetAsync(owner)).Egress);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal(2, events.OfType<PolicyEgressAdded>().Count());
        PolicyEgressRemoved taken = Assert.Single(events.OfType<PolicyEgressRemoved>());
        Assert.Equal(("example.com", removed.Revision), (taken.Entry.Host, taken.Revision.ToString()));
    }

    [Theory]
    [InlineData("localhost", 443, "https")]
    [InlineData("example.com", 8443, "https")]
    [InlineData("example.com", 443, "http")]
    [InlineData("*.com", 443, "https")]
    [InlineData("10.0.0.1", 443, "https")]
    public async Task An_entry_that_is_not_one_is_refused_and_changes_nothing(string host, int port, string scheme)
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        PolicyBody before = await GetAsync(owner);

        HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => SetAsync(owner, new PolicySetBody("read-only", AddEgress: [Example, new PolicyEgressBody(host, port, scheme)])));

        // Neither the valid entry before it nor the mode was applied.
        Assert.Equal(ErrorCodes.TextMalformed.Value, refused.Code);
        Assert.Equal(before.Revision, (await GetAsync(owner)).Revision);
        Assert.Empty((await bench.EventsAsync()).OfType<PolicyEgressAdded>());
    }

    private static Task<PolicyBody> GetAsync(TestClient client) => client.CallAsync<EmptyBody, PolicyBody>(UiMethods.PolicyGet, new EmptyBody());

    private static Task<PolicyBody> SetAsync(TestClient client, PolicySetBody change) => client.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, change);
}
