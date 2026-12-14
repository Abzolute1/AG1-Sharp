using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Mcp;

/// <summary>
/// <c>mcp.called</c> (plan revision 112, design notes C11): the session's record of a call, accepted only from one of
/// its own operations while it runs, naming a server and a tool by their rules; it changes no table.
/// </summary>
public sealed class McpCalledTests : OpenJournalTest
{
    private static readonly Sha256Digest D1 = Sha256Digest.Compute("one"u8);
    private static readonly Sha256Digest D2 = Sha256Digest.Compute("two"u8);

    [Fact]
    public async Task A_running_operation_records_its_call()
    {
        OperationId operation = await Session.StartNewOperationAsync("mcp_call");

        AppendReceipt receipt = await Session.AppendAsync(Called(operation));

        // It changes no table: the operation is as it was, still running.
        Assert.Equal(Ag1.Domain.StateMachines.OperationState.Started, (await OperationAsync(operation)).State);
        Assert.True(receipt.LastSeq.Value >= receipt.FirstSeq.Value);
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_call_of_an_operation_that_is_not_running_or_unknown_or_badly_named_is_refused()
    {
        OperationId proposed = await Session.ProposeAsync(kind: "mcp_call");
        OperationId settled = await Session.StartNewOperationAsync("mcp_call");
        _ = await Session.SucceedAsync(settled);
        OperationId running = await Session.StartNewOperationAsync("mcp_call");

        await RejectedAsync(ErrorCodes.PreconditionViolated, Called(proposed));
        await RejectedAsync(ErrorCodes.PreconditionViolated, Called(settled));
        await RejectedAsync(ErrorCodes.EntityNotFound, Called(new OperationId(424_242)));
        await RejectedAsync(ErrorCodes.PayloadInvalid, Called(running) with { Server = "Fixture" });
        await RejectedAsync(ErrorCodes.PayloadInvalid, Called(running) with { Tool = string.Empty });
        JournalAssert.Valid(Journal);
    }

    private static McpCalled Called(OperationId operation) => new(operation, "fixture", "echo", D1, D2, D1, D2, IsError: false);
}
