using System.CommandLine;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Journal;
using Microsoft.Extensions.Logging;

namespace Ag1.JournalTool;

/// <summary>
/// <c>verify &lt;dir&gt; [--json]</c>: full verification. Exit 0 when the journal is valid, 2 on an integrity
/// failure, 3 when the journal is locked or unreadable.
/// </summary>
internal static class VerifyCommand
{
    public static Command Create(Option<bool> verbose)
    {
        var directory = new Argument<string>("dir") { Description = "The journal directory." };
        var json = new Option<bool>("--json") { Description = "Write the result as one JSON object." };
        var command = new Command("verify", "Verify the hash chain, payloads, projections and blobs of a journal.");
        command.Arguments.Add(directory);
        command.Options.Add(json);
        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Run(
            parseResult.GetValue(directory)!,
            parseResult.GetValue(json),
            new StderrLogger(parseResult.GetValue(verbose)),
            cancellationToken)));
        return command;
    }

    public static int Run(string directory, bool json, ILogger logger, CancellationToken cancellationToken)
    {
        JournalVerification verification;
        try
        {
            ToolLog.Verifying(logger, directory);
            verification = SqliteJournal.Verify(directory, cancellationToken);
        }
        catch (JournalException error)
        {
            ToolLog.Unreadable(logger, error.Code.Value, error.Message);
            return ExitCodes.Unreadable;
        }

        ToolLog.Verified(logger, verification.IsValid, verification.EventCount);
        if (json)
        {
            WriteJson(verification);
        }
        else
        {
            WriteText(directory, verification);
        }

        return verification.IsValid ? ExitCodes.Success : ExitCodes.IntegrityFailure;
    }

    private static void WriteText(string directory, JournalVerification verification)
    {
        Console.Out.WriteLine($"journal: {Path.GetFullPath(directory)}");
        Console.Out.WriteLine($"valid:   {(verification.IsValid ? "yes" : "no")}");
        Console.Out.WriteLine($"events:  {verification.EventCount}");
        Console.Out.WriteLine($"head:    {verification.HeadSeq}");
        Console.Out.WriteLine($"epoch:   {verification.Epoch}");
        Console.Out.WriteLine($"blobs:   {verification.BlobCount}");
        if (!verification.IsValid)
        {
            string position = verification.FirstBadSeq is { } seq ? $" at sequence {seq}" : string.Empty;
            Console.Out.WriteLine($"failure: {verification.FailureCode}{position}");
            Console.Out.WriteLine($"detail:  {verification.Detail}");
        }

        foreach (string orphan in verification.OrphanBlobs)
        {
            Console.Out.WriteLine($"orphan blob file (ignored): {orphan}");
        }
    }

    private static void WriteJson(JournalVerification verification)
    {
        using Stream output = Console.OpenStandardOutput();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("valid", verification.IsValid);
            writer.WriteNumber("events", verification.EventCount);
            writer.WriteNumber("headSeq", verification.HeadSeq.Value);
            writer.WriteNumber("epoch", verification.Epoch.Value);
            writer.WriteNumber("blobs", verification.BlobCount);
            WriteNullable(writer, "failureCode", verification.FailureCode?.Value);
            if (verification.FirstBadSeq is { } seq)
            {
                writer.WriteNumber("firstBadSeq", seq.Value);
            }
            else
            {
                writer.WriteNull("firstBadSeq");
            }

            WriteNullable(writer, "detail", verification.Detail);
            writer.WriteStartArray("orphanBlobs");
            foreach (string orphan in verification.OrphanBlobs)
            {
                writer.WriteStringValue(orphan);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        output.WriteByte((byte)'\n');
    }

    private static void WriteNullable(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteString(name, value);
        }
    }
}
