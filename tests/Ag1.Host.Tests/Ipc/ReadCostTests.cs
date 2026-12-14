using Ag1.Contracts.Ipc;
using Ag1.Host.Events;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Tools.Catalog;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// Reads that no longer grow with history (audit 2026-12-02, J3, J7): a conversation asked for again at the same stream version
/// is the answer already made, and asked for after the stream grew is read again; <c>session.list</c> says of each session what
/// the per-session reads said, from one query.
/// </summary>
public sealed class ReadCostTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_conversation_asked_for_again_at_the_same_version_is_not_read_again_and_is_after_the_stream_grew()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("First."), ModelScript.Say("Second.")));
        await owner.PromptAsync(session.SessionId, "One.");
        var conversations = new ConversationReader(bench.Reader, bench.Blobs, ToolCatalog.CreateDefault());
        var read = new ConversationReadBody(session.SessionId, 10);

        ConversationBody first = await conversations.ReadAsync(read, Ct);
        ConversationBody again = await conversations.ReadAsync(read, Ct);
        await owner.PromptAsync(session.SessionId, "Two.");
        ConversationBody grown = await conversations.ReadAsync(read, Ct);

        Assert.Same(first, again);
        Assert.NotSame(first, grown);
        Assert.Equal(["First.", "Second."], grown.Turns.Select(static turn => turn.Answers.Single().Text), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Session_list_says_of_each_session_its_title_run_and_last_time_from_one_query()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody asked = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Done.")));
        SessionInfoBody quiet = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script());
        await owner.PromptAsync(asked.SessionId, "Tidy the notes\nand more");
        var facts = new SessionFacts(bench.Reader, bench.Blobs);

        List<SessionInfoBody> listed = await facts.ListAsync(static _ => false, Ct);

        foreach (SessionInfoBody one in listed)
        {
            (string? title, DateTimeOffset? last) = await facts.ReadAsync(one.SessionId, Ct);
            Assert.Equal((title, last), (one.Title, one.LastActivityUtc));
            Assert.Equal(SessionRunStates.Idle, one.Run);
        }

        Assert.Equal("Tidy the notes", listed.Single(one => one.SessionId == asked.SessionId).Title);
        Assert.Null(listed.Single(one => one.SessionId == quiet.SessionId).Title);
        Assert.Equal(SessionRunStates.NeedsApproval, (await facts.ListAsync(id => id == quiet.SessionId, Ct)).Single(one => one.SessionId == quiet.SessionId).Run);
    }
}
