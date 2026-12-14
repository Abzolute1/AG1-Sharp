using System.Text.Json;
using Ag1.Cli.Commands;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s context explain</c> (design spec §7.12.7, AC-4.28; plan revision 55, E1): each request's statistics and
/// the ledger, read through <c>journal.read</c>; one request with the entries it made and the ledger after it; and the
/// refusals.
/// </summary>
public sealed class ContextExplainTests
{
    private static readonly SessionId Session = new(7);
    private static readonly TurnId Turn = new(8);
    private static readonly Sha256Digest Zero = Sha256Digest.Compute([]);


    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        ScriptedTerminal terminal = ScriptedTerminal.ApprovingHostControl();
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }

    [Fact]
    public async Task A_session_is_explained_request_by_request_and_one_request_alone()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionId session = (await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("One."), ModelScript.Say("Two.")))).SessionId;
        await owner.PromptAsync(session, "first");
        await owner.PromptAsync(session, "second");

        (int all, ScriptedTerminal explained) = await AgAsync(bench, "context", "explain", "--session", session.ToString());
        (int one, ScriptedTerminal second) = await AgAsync(bench, "context", "explain", "--session", session.ToString(), "--request", "2");
        (int past, ScriptedTerminal beyond) = await AgAsync(bench, "context", "explain", "--session", session.ToString(), "--request", "3");
        (int unknown, ScriptedTerminal none) = await AgAsync(bench, "context", "explain", "--session", new SessionId(999_999).ToString());
        (int malformed, _) = await AgAsync(bench, "context", "explain", "--session", "not-an-id");
        (int zero, _) = await AgAsync(bench, "context", "explain", "--session", session.ToString(), "--request", "0");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success), (all, one));
        Assert.StartsWith($"session {session}: 2 requests\n", explained.Output, StringComparison.Ordinal);
        Assert.Contains("\n1  trn_", explained.Output, StringComparison.Ordinal);
        Assert.Contains("\n2  trn_", explained.Output, StringComparison.Ordinal);
        Assert.EndsWith("ledger: 0 messages reduced\n", explained.Output, StringComparison.Ordinal);
        Assert.StartsWith($"request 2 of session {session}: turn trn_", second.Output, StringComparison.Ordinal);
        Assert.Contains("\nrebase: no\n", second.Output, StringComparison.Ordinal);
        Assert.Equal((ExitCodes.Failure, ExitCodes.Failure, ExitCodes.Usage, ExitCodes.Usage), (past, unknown, malformed, zero));
        Assert.Equal($"ag1s: session {session} has 2 requests; there is no request 3.", Assert.Single(beyond.Errors));
        Assert.StartsWith("ag1s: the journal has no event of session ", Assert.Single(none.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public void Rebases_compactions_the_ledger_and_requests_from_before_schema_4_are_explained()
    {
        var artifact = new ArtifactId(5);
        JournalEventBody[] events =
        [
            Event(1, new ContextCompiled(Turn, 1, Zero, new ContextStats(1, 1, 1, 1, 10))),
            Event(2, new ContextReduced(Turn, 2, [new ReducedMessage(3, Rung.ResultStub, Zero, artifact)])),
            Event(3, new ContextRebased(Turn, 2, RebaseReason.Pressure, 2, 900, 400)),
            Event(4, Compiled(2, rebase: true)),
            Event(5, new CompactionActivated(new CompactionId(9), artifact, 4, 5)),
            Event(6, new ContextReduced(Turn, 3, [new ReducedMessage(3, Rung.MetadataEvicted, Zero, artifact)])),
            Event(7, Compiled(3, rebase: false)),
        ];

        string all = ContextExplanation.All(Session, events);
        string first = ContextExplanation.One(Session, 1, events);
        string second = ContextExplanation.One(Session, 2, events);
        string third = ContextExplanation.One(Session, 3, events);

        Assert.Contains("\n1  trn_00000000000000000000000000000008/1  statistics not recorded (compiled before journal schema 4)\n", all, StringComparison.Ordinal);
        Assert.Contains("\n2  trn_00000000000000000000000000000008/2  900>400  1000  780  300  4  50  60  300  0  2  pressure  R1=1\n", all, StringComparison.Ordinal);
        Assert.Contains("\ncompaction cpt_00000000000000000000000000000009: messages up to 4 summarised in art_00000000000000000000000000000005, kept from 5\n", all, StringComparison.Ordinal);
        Assert.Contains("\n3  trn_00000000000000000000000000000008/3  900>400  1000  780  300  4  50  60  300  0  2  no  R1=1\n", all, StringComparison.Ordinal);
        Assert.EndsWith("ledger: 1 message reduced\n  message 3: MetadataEvicted, form " + Zero.ToString()[..12] + ", artifact art_00000000000000000000000000000005\n", all, StringComparison.Ordinal);
        Assert.Contains("statistics not recorded", first, StringComparison.Ordinal);
        Assert.Contains("\nrebase: yes (pressure)\n", second, StringComparison.Ordinal);
        Assert.Contains("\nledger entries of this request: 1\n  message 3: ResultStub", second, StringComparison.Ordinal);
        Assert.EndsWith("ledger after this request: 1 message reduced\n  message 3: ResultStub, form " + Zero.ToString()[..12] + ", artifact art_00000000000000000000000000000005\n", second, StringComparison.Ordinal);
        Assert.Contains("\nrebase: no\n", third, StringComparison.Ordinal);
        Assert.Contains("\nledger entries of this request: 1\n  message 3: MetadataEvicted", third, StringComparison.Ordinal);
    }

    private static ContextCompiled Compiled(int request, bool rebase) => new(
        Turn,
        request,
        Zero,
        new ContextStats(4, 1, 1, 1, 700),
        new CompileReport(Zero, 900, 400, 1_000, 780, 300, 4, 50, 60, 300, 0, 2, rebase, new RungCounts(1, 0, 0, 0, 0, 0, 0)),
        new RequestParts(Zero, Zero, Zero, 1_024, ModelEffort.Medium, []));

    private static JournalEventBody Event(long seq, EventPayload payload)
    {
        EventDescriptor descriptor = EventRegistry.DescriptorOf(payload);
        using JsonDocument document = JsonDocument.Parse(EventRegistry.Encode(payload));
        return new JournalEventBody(seq, "session/" + Session, seq, descriptor.Type, descriptor.SchemaVersion, DateTimeOffset.UnixEpoch, document.RootElement.Clone());
    }
}
