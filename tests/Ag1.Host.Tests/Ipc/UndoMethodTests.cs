using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>op.undo</c> through the Host (design spec P4.4 contract 18; plan revision 50, U7): owner only; the Host finds
/// the operation's session itself; the owner who sends it is asked about exactly that change; the real tool host
/// removes the file the change created; a second undo of the same change, and an operation nobody has, are refused.
/// </summary>
public sealed class UndoMethodTests
{
    private const string Write = """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""";

    [Fact]
    public async Task The_owner_undoes_a_change_once_and_the_file_the_change_created_is_gone()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        WorkspaceGrant workspace = await bench.GrantAsync(root);
        TestClient owner = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(
            UiMethods.SessionCreate,
            new SessionCreateBody(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "write", Write)), ModelScript.Say("Done.")), "autonomous"));
        await owner.PromptAsync(session.SessionId, "Write it.");
        OperationId write = (await bench.EventsAsync()).OfType<OpProposed>().Single(static proposed => string.Equals(proposed.Kind, "write", StringComparison.Ordinal)).OperationId;

        HostCallException automated = await Assert.ThrowsAsync<HostCallException>(() => automation.CallAsync<OpUndoBody, OpUndoResultBody>(UiMethods.OpUndo, new OpUndoBody(write)));
        OpUndoResultBody undone = await owner.CallAsync<OpUndoBody, OpUndoResultBody>(UiMethods.OpUndo, new OpUndoBody(write));
        HostCallException again = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<OpUndoBody, OpUndoResultBody>(UiMethods.OpUndo, new OpUndoBody(write)));
        HostCallException unknown = await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<OpUndoBody, OpUndoResultBody>(UiMethods.OpUndo, new OpUndoBody(OperationId.New(new Ag1.Domain.Ports.UuidV7IdSource(TimeProvider.System)))));

        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, automated.Code);
        Assert.Equal((write, session.SessionId, "completed", (string?)null), (undone.OperationId, undone.SessionId, undone.Outcome, undone.Reason));
        Assert.False(File.Exists(Path.Combine(root, "out.txt")));
        Assert.Equal((ErrorCodes.UndoNotPossible.Value, ErrorCodes.UndoNotPossible.Value), (again.Code, unknown.Code));
        ApprovalRequestedBody asked = owner.ControlQuestions.Single(static question => string.Equals(question.Subject, ApprovalSubjects.Undo, StringComparison.Ordinal));
        Assert.Equal("out.txt", asked.Fields.Single(static field => string.Equals(field.Label, "File", StringComparison.Ordinal)).Value);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Single(events.OfType<UndoCompleted>(), completed => completed.OperationId == write);
        Assert.Single(events.OfType<OpSucceeded>(), succeeded => events.OfType<OpProposed>().Any(proposed => proposed.OperationId == succeeded.OperationId && string.Equals(proposed.Kind, "undo.restore", StringComparison.Ordinal)));
    }
}
