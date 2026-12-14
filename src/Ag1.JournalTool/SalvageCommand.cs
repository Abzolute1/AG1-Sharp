using System.CommandLine;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Journal;

namespace Ag1.JournalTool;

/// <summary>
/// <c>salvage &lt;dir&gt;</c>: rebuilds a journal that fails verification from its events up to the first damaged one,
/// keeping the damaged database in the journal's <c>backups</c> folder (audit J1). The Host must be stopped. Exit 0 when the
/// journal was rebuilt or already verified, 3 when it is locked or nothing can be read, 1 on any other failure; in every
/// failure nothing was changed.
/// </summary>
internal static class SalvageCommand
{
    public static Command Create()
    {
        var directory = new Argument<string>("dir") { Description = "The journal directory." };
        var command = new Command("salvage", "Rebuild a damaged journal from its events up to the first damaged one; the damaged file is kept.");
        command.Arguments.Add(directory);
        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Run(parseResult.GetValue(directory)!, TimeProvider.System, cancellationToken)));
        return command;
    }

    public static int Run(string directory, TimeProvider time, CancellationToken cancellationToken)
    {
        JournalSalvage salvage;
        try
        {
            salvage = SqliteJournal.Salvage(directory, time, new UuidV7IdSource(time), cancellationToken);
        }
        catch (JournalException error)
        {
            Console.Error.WriteLine($"salvage: {error.Code}: {error.Message}");
            return error.Code == ErrorCodes.JournalLocked || error.Code == ErrorCodes.JournalUnreadable || error.Code == ErrorCodes.NotAJournal
                ? ExitCodes.Unreadable
                : ExitCodes.Failure;
        }

        Console.Out.WriteLine($"journal:  {Path.GetFullPath(directory)}");
        if (!salvage.Salvaged)
        {
            Console.Out.WriteLine($"The journal verifies ({salvage.EventsKept} events); nothing was changed.");
            return ExitCodes.Success;
        }

        Console.Out.WriteLine($"problem:  {salvage.Problem}");
        Console.Out.WriteLine($"kept:     {salvage.EventsKept} events{(salvage.EventsRecorded is { } recorded ? $" of {recorded}" : string.Empty)}");
        if (salvage.FirstBadSeq is { } bad)
        {
            Console.Out.WriteLine($"lost:     from sequence {bad}");
        }

        Console.Out.WriteLine($"blobs:    {salvage.BlobsIndexed} indexed, {salvage.BlobsLost} missing or damaged");
        Console.Out.WriteLine(salvage.SecretsLost ? "vault:    unreadable; set every stored key again" : $"vault:    {salvage.SecretsKept} stored values kept");
        Console.Out.WriteLine($"damaged:  {salvage.DamagedCopy}");
        Console.Out.WriteLine("Start AG1 Sharp again: it recovers the rebuilt journal on a new epoch.");
        return ExitCodes.Success;
    }
}
