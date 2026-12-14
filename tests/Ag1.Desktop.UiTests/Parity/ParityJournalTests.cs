using Ag1.Contracts.Events;

namespace Ag1.Desktop.UiTests.Parity;

/// <summary>
/// AC-6.04's comparison itself (plan revision 96, C40): only the four fields Windows assigns are left out, and only in the events that
/// carry them; any other difference, a type, a count or one byte of another payload, is found.
/// </summary>
public sealed class ParityJournalTests
{
    private static readonly (string Type, string Payload)[] Cli =
    [
        (EventTypes.WorkspaceGranted, """{"fileId":"01","rootPath":"C:\\w"}"""),
        (EventTypes.ContainmentLaunched, """{"pid":10,"tier":"Write"}"""),
        (EventTypes.ContainmentExited, """{"exitCode":0,"peakJobMemoryBytes":100,"pid":10}"""),
        (EventTypes.TurnEnded, """{"outcome":"EndTurn"}"""),
    ];

    [Fact]
    public void The_fields_Windows_assigns_are_left_out_and_nothing_else()
    {
        ParityJournal cli = ParityJournal.Of(Cli);
        ParityJournal desktop = ParityJournal.Of(
        [
            (EventTypes.WorkspaceGranted, """{"fileId":"02","rootPath":"C:\\w"}"""),
            (EventTypes.ContainmentLaunched, """{"pid":20,"tier":"Write"}"""),
            (EventTypes.ContainmentExited, """{"exitCode":0,"peakJobMemoryBytes":200,"pid":20}"""),
            (EventTypes.TurnEnded, """{"outcome":"EndTurn"}"""),
        ]);

        Assert.Empty(cli.DifferencesFrom(desktop));
    }

    [Fact]
    public void The_file_identities_the_guard_reads_are_left_out_and_nothing_else_of_its_events()
    {
        // Row D-P6-29: the guard's target revisions, and the result of an identity read, are facts Windows assigns.
        static ParityJournal Guard(string target, string identity, string other, string observed) => ParityJournal.Of(
        [
            (EventTypes.OpProposed, """{"kind":"guard.identity","operationId":"opn_1"}"""),
            (EventTypes.OpSucceeded, "{\"effect\":\"None\",\"operationId\":\"opn_1\",\"resultDigest\":\"" + identity + "\"}"),
            (EventTypes.OpProposed, """{"kind":"write","operationId":"opn_2"}"""),
            (EventTypes.OpSucceeded, "{\"effect\":\"Committed\",\"operationId\":\"opn_2\",\"resultDigest\":\"" + other + "\"}"),
            (EventTypes.GuardObserved, "{\"resultDigest\":\"" + observed + "\",\"targetRevision\":\"" + target + "\",\"tool\":\"write\"}"),
            (EventTypes.GuardCleared, "{\"targetRevision\":\"" + target + "\"}"),
        ]);
        ParityJournal cli = Guard("t1", "i1", "w1", "r1");

        Assert.Empty(cli.DifferencesFrom(Guard("t2", "i2", "w1", "r1")));
        Assert.Single(cli.DifferencesFrom(Guard("t1", "i1", "w2", "r1")));
        Assert.Single(cli.DifferencesFrom(Guard("t1", "i1", "w1", "r2")));
    }

    [Fact]
    public void Any_other_difference_is_found()
    {
        ParityJournal cli = ParityJournal.Of(Cli);

        Assert.Single(cli.DifferencesFrom(ParityJournal.Of([Cli[0], (EventTypes.ContainmentLaunched, """{"pid":10,"tier":"WriteNet"}"""), Cli[2], Cli[3]])));
        Assert.Single(cli.DifferencesFrom(ParityJournal.Of([(EventTypes.WorkspaceGranted, """{"fileId":"01","rootPath":"C:\\x"}"""), Cli[1], Cli[2], Cli[3]])));
        Assert.Single(cli.DifferencesFrom(ParityJournal.Of([.. Cli[..3], (EventTypes.TurnEnded, """{"outcome":"Cancelled"}""")])));
        Assert.Single(cli.DifferencesFrom(ParityJournal.Of([.. Cli[..3], (EventTypes.TurnStarted, """{"outcome":"EndTurn"}""")])));
        Assert.Single(cli.DifferencesFrom(ParityJournal.Of(Cli[..3])));
        Assert.Single(cli.DifferencesFrom(ParityJournal.Of([.. Cli[..2], (EventTypes.ContainmentExited, """{"exitCode":1,"peakJobMemoryBytes":100,"pid":10}"""), Cli[3]])));
    }
}
