using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Host.Events;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>conversation.result</c> (2026-12-03): one tool call's result read on demand by its id, as the tool recorded it (its data, not the words the model was shown), a
/// page at a time; a call that gave nothing says why; a call id a server gave again in a later turn names the latest call unless the
/// turn is named; open to an automation connection as <c>conversation.read</c> is.
/// </summary>
public sealed class CallResultTests
{
    private static readonly SessionId Session = new(5);
    private static readonly TurnId Turn = new(6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_calls_result_is_read_by_its_id_as_the_tool_recorded_it_and_a_call_that_gave_nothing_says_why()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "hello\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(root, "later.txt"), "goodbye\n", Ct);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "read", """{"path":"notes.txt"}"""), ("c2", "read", """{"path":"missing.txt"}"""), ("c3", "read", """{"lines":3}""")),
            ModelScript.Say("Read what there was."),
            ModelScript.Call(("c1", "read", """{"path":"later.txt"}""")),
            ModelScript.Say("Read it too.")));
        await owner.PromptAsync(session.SessionId, "Read the notes.");
        await owner.PromptAsync(session.SessionId, "And the other.");
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        TurnId first = (await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 2))).Turns[0].TurnId;

        CallResultBody latest = await automation.CallAsync<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, new CallResultReadBody(session.SessionId, "c1"));
        CallResultBody earlier = await owner.CallAsync<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, new CallResultReadBody(session.SessionId, "c1", first));
        CallResultBody failed = await owner.CallAsync<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, new CallResultReadBody(session.SessionId, "c2"));
        CallResultBody refused = await owner.CallAsync<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, new CallResultReadBody(session.SessionId, "c3"));
        HostCallException unknown = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, new CallResultReadBody(session.SessionId, "c9")));

        Assert.Contains("goodbye", latest.Text, StringComparison.Ordinal);
        Assert.Equal((first, 1, "read", CallOutcomes.Done), (earlier.TurnId, earlier.Request, earlier.Tool, earlier.Outcome));
        // The tool's data as its receipt keeps it (canonical JSON, its keys in order), not the words the model was shown.
        using (JsonDocument data = JsonDocument.Parse(earlier.Text))
        {
            Assert.Equal("notes.txt", data.RootElement.GetProperty("path").GetString());
            Assert.Contains("hello", data.RootElement.GetProperty("text").GetString(), StringComparison.Ordinal);
        }

        Assert.DoesNotContain("<untrusted", earlier.Text, StringComparison.Ordinal);
        Assert.Equal((earlier.Text.Length, (int?)null), (earlier.Length, earlier.NextOffset));
        Assert.Equal((CallOutcomes.Failed, true), (failed.Outcome, failed.IsError));
        Assert.Contains("missing.txt", failed.Detail, StringComparison.Ordinal);
        Assert.Equal((CallOutcomes.Refused, string.Empty), (refused.Outcome, refused.Text));
        Assert.False(string.IsNullOrWhiteSpace(refused.Detail));
        Assert.Equal(ErrorCodes.EntityNotFound.Value, unknown.Code);
    }

    [Fact]
    public async Task A_result_uses_the_journaled_known_state_write_when_the_raw_call_omitted_its_precondition()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("w1", "write", """{"path":"notes.txt","content":"hello\n"}""")),
            ModelScript.Say("Written.")));
        await owner.PromptAsync(session.SessionId, "Write the notes.");

        CallResultBody result = await owner.CallAsync<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, new CallResultReadBody(session.SessionId, "w1"));

        Assert.Equal(("w1", "write", CallOutcomes.Done, (bool?)null), (result.CallId, result.Tool, result.Outcome, result.IsError));
        Assert.Null(result.Detail);
    }

    [Fact]
    public void A_long_result_is_read_in_pages_that_never_split_a_character()
    {
        string text = new string('a', CallResultLimits.PageChars - 1) + "\U0001F600" + new string('b', 10);
        var call = new ConversationCallBody("c1", "shell", "dir", "{}", CallOutcomes.Done);

        CallResultBody first = ToolResultReader.Page(new CallResultReadBody(Session, "c1"), Turn, 1, call, text);
        CallResultBody second = ToolResultReader.Page(new CallResultReadBody(Session, "c1", Offset: first.NextOffset!.Value), Turn, 1, call, text);
        CallResultBody past = ToolResultReader.Page(new CallResultReadBody(Session, "c1", Offset: text.Length + 5), Turn, 1, call, text);

        Assert.Equal((0, CallResultLimits.PageChars - 1, text.Length), (first.Offset, first.Text.Length, first.Length));
        Assert.Equal(first.Text + second.Text, text);
        Assert.Null(second.NextOffset);
        Assert.Equal((string.Empty, text.Length, (int?)null), (past.Text, past.Offset, past.NextOffset));
    }
}
