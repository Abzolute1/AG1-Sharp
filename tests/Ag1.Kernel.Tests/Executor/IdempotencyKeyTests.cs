using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using Ag1.Tools.Catalog;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// The idempotency key of a model's call names the request of the turn that made it (audit 2026-12-02 K9): a server that gives the
/// calls of every answer the same ids gets each call run and answered, never an earlier call's result; and an operation keyed as a
/// build before the change keyed it, by the call's id alone, still resolves.
/// </summary>
public sealed class IdempotencyKeyTests
{
    private const string Read = """{"path":"notes.txt"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_same_call_id_and_arguments_in_a_later_answer_of_the_turn_run_again_and_get_their_own_result()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Tools.Files["notes.txt"] = "first\n";
        var model = new ReactiveModel(
            _ => ModelScript.Call(("call_0", "read", Read)),
            _ =>
            {
                // The file changes between the two reads, and the server names the second call as it named the first.
                bench.Tools.Files["notes.txt"] = "second\n";
                return ModelScript.Call(("call_0", "read", Read));
            },
            _ => ModelScript.Say("Done."));
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("read it twice", Ct);

        Assert.Equal((TurnOutcome.EndTurn, 3), (result.Outcome, result.Requests));
        Assert.Equal(2, bench.Tools.ToolCalls.Count(static call => call.Tool is "read"));
        Assert.Equal(2, (await bench.EventsAsync(session.SessionId)).OfType<OpProposed>().Count(static proposed => proposed.Kind is "read"));
        Assert.Contains("second", model.Requests[2].ToolResults()[^1].Content, StringComparison.Ordinal);
    }

    [Fact]
    public void A_key_s_call_id_names_its_request_and_stays_within_256_characters()
    {
        string longest = new('x', ToolResultResolver.MaxCallIdLength);

        Assert.Equal("r2:call_0", ToolResultResolver.KeyCallId("call_0", 2));
        Assert.NotEqual(ToolResultResolver.KeyCallId("call_0", 1), ToolResultResolver.KeyCallId("call_0", 2), StringComparer.Ordinal);
        Assert.InRange(ToolResultResolver.KeyCallId(longest, 12).Length, 1, ToolResultResolver.MaxCallIdLength);
        Assert.NotEqual(ToolResultResolver.KeyCallId(longest, 12), ToolResultResolver.KeyCallId(longest[..^1] + "y", 12), StringComparer.Ordinal);
    }

    [Fact]
    public async Task An_operation_keyed_by_the_call_id_alone_as_an_earlier_build_keyed_it_still_resolves()
    {
        var record = new SessionRecord(new SessionId(0x5E6));
        var turn = new TurnId(0x7F);
        ToolCatalog catalog = ToolCatalog.CreateDefault();
        var call = new ToolCallBlock("toolu_01", "read", Read);
        Assert.True(catalog.TryPrepare(call.Name, call.Arguments, out PreparedToolCall? prepared, out _));
        var key = ActionDigests.ComputeIdempotencyKey(record.SessionId, turn, call.Id, ActionDigests.ComputeArgsDigest(call.Name, prepared.ArgsCanonical.Span));
        record.Apply(new OpProposed(new OperationId(9), call.Name, key, Domain.Primitives.Sha256Digest.Compute(Encoding.UTF8.GetBytes(call.Id))));
        record.Apply(new OpDenied(new OperationId(9), "UserDenied"));

        ToolResult result = await new ToolResultResolver(record, catalog, new NoBlobs()).ResolveAsync(turn, call, 3, Ct);

        Assert.Equal(new OperationId(9), result.OperationId);
        Assert.Contains("The user said no, so it did not run.", result.Content, StringComparison.Ordinal);
    }

    /// <summary>A blob store the resolver never reads for an operation that did not run.</summary>
    private sealed class NoBlobs : Domain.Ports.IBlobStore
    {
        public ValueTask<Domain.Ports.BlobReference> PutAsync(Stream content, CancellationToken cancellationToken) => throw new InvalidOperationException("not read");

        public ValueTask<Stream> OpenReadAsync(Domain.Primitives.Sha256Digest digest, CancellationToken cancellationToken) => throw new InvalidOperationException("not read");

        public ValueTask<bool> ExistsAsync(Domain.Primitives.Sha256Digest digest, CancellationToken cancellationToken) => throw new InvalidOperationException("not read");
    }
}
