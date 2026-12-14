using System.CommandLine;
using Ag1.Domain.Errors;
using Ag1.Journal;

namespace Ag1.JournalTool;

/// <summary><c>stats &lt;dir&gt;</c>: prints the row counts of the journal's tables.</summary>
internal static class StatsCommand
{
    public static Command Create()
    {
        var directory = new Argument<string>("dir") { Description = "The journal directory." };
        var command = new Command("stats", "Print the row counts of a journal.");
        command.Arguments.Add(directory);
        command.SetAction((parseResult, cancellationToken) => RunAsync(parseResult.GetValue(directory)!, cancellationToken));
        return command;
    }

    private static async Task<int> RunAsync(string directory, CancellationToken cancellationToken)
    {
        try
        {
            JournalStatistics statistics;
            JournalReader reader = SqliteJournal.OpenReader(directory);
            await using (reader.ConfigureAwait(false))
            {
                statistics = await reader.GetStatisticsAsync(cancellationToken).ConfigureAwait(false);
            }

            Print(directory, statistics);
            return ExitCodes.Success;
        }
        catch (JournalException error)
        {
            await Console.Error.WriteLineAsync($"{error.Code}: {error.Message}");
            return ExitCodes.Unreadable;
        }
    }

    private static void Print(string directory, JournalStatistics statistics)
    {
        Console.Out.WriteLine($"journal:    {Path.GetFullPath(directory)}");
        Console.Out.WriteLine($"head:       {statistics.HeadSeq}");
        Console.Out.WriteLine($"epoch:      {statistics.Epoch}");
        Console.Out.WriteLine($"events:     {statistics.Events}");
        Console.Out.WriteLine($"epochs:     {statistics.Epochs}");
        Console.Out.WriteLine($"sessions:   {statistics.Sessions}");
        Console.Out.WriteLine($"operations: {statistics.Operations}");
        foreach (KeyValuePair<string, long> state in statistics.OperationsByState)
        {
            Console.Out.WriteLine($"  {state.Key}: {state.Value}");
        }

        Console.Out.WriteLine($"approvals:  {statistics.Approvals}");
        Console.Out.WriteLine($"tickets:    {statistics.Tickets}");
        Console.Out.WriteLine($"blobs:      {statistics.Blobs} ({statistics.BlobBytes} bytes)");
        Console.Out.WriteLine($"workspaces: {statistics.WorkspaceGrants}");
        Console.Out.WriteLine($"toolchains: {statistics.ToolchainGrants}");
    }
}
