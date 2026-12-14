using System.Security.Cryptography;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Journal.Storage;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Verification;

/// <summary>
/// Full verification of a journal directory, read-only: file soundness, the whole hash chain, every payload
/// against the event registry, projections against a rebuild from the events, and every indexed blob against its
/// digest. Reports the first failure; an unreadable journal is an exception, a damaged one is a result.
/// </summary>
internal static class JournalVerifier
{
    private const int PageSize = 2048;
    private const int SqliteCorrupt = 11;
    private const int SqliteNotADatabase = 26;

    public static JournalVerification Verify(JournalPaths paths, CancellationToken cancellationToken)
    {
        try
        {
            using JournalDatabase database = JournalDatabase.OpenForRead(paths);
            return VerifyOpen(paths, database, cancellationToken);
        }
        catch (SqliteException error) when (error.SqliteErrorCode is SqliteCorrupt or SqliteNotADatabase)
        {
            return Failure(ErrorCodes.NotAJournal, firstBadSeq: null, $"SQLite cannot read the file: {error.Message}");
        }
        catch (SqliteException error)
        {
            throw new JournalException(ErrorCodes.JournalUnreadable, $"The journal at '{paths.Directory}' is locked or unreadable ({SqliteFailure.Codes(error)}).", error);
        }
        catch (IOException error)
        {
            throw new JournalException(ErrorCodes.JournalUnreadable, $"The journal at '{paths.Directory}' is locked or unreadable.", error);
        }
    }

    private static JournalVerification VerifyOpen(JournalPaths paths, JournalDatabase database, CancellationToken cancellationToken)
    {
        database.BeginRead();
        if (CheckHeader(database) is { } headerFailure)
        {
            return headerFailure;
        }

        using var tables = new JournalTables(database);
        Seq headSeq;
        Sha256Digest headHash;
        Epoch epoch;
        try
        {
            (headSeq, headHash, epoch) = database.ReadHead();
        }
        catch (Exception error) when (error is Ag1Exception or FormatException or OverflowException)
        {
            return Failure(ErrorCodes.NotAJournal, firstBadSeq: null, $"The journal's meta table is damaged: {error.Message}");
        }

        using var rebuilder = new ProjectionRebuilder();
        Walk walk = WalkEvents(tables, rebuilder, cancellationToken);
        JournalVerification summary = new(IsValid: true, walk.Count, headSeq, epoch, BlobCount: 0, OrphanBlobs: []);
        if (walk.Failure is { } eventFailure)
        {
            return summary with { IsValid = false, FailureCode = eventFailure.Code, FirstBadSeq = eventFailure.Seq, Detail = eventFailure.Detail };
        }

        if (walk.Count != headSeq.Value || walk.LastHash != headHash)
        {
            return summary with
            {
                IsValid = false,
                FailureCode = ErrorCodes.HashChainBroken,
                FirstBadSeq = new Seq(Math.Max(walk.Count, 1)),
                Detail = "The head recorded in meta is not the last event.",
            };
        }

        if (rebuilder.FirstDifference(tables) is { } difference)
        {
            return summary with { IsValid = false, FailureCode = ErrorCodes.ProjectionMismatch, Detail = difference };
        }

        return CheckBlobs(paths, tables, summary, cancellationToken);
    }

    private static JournalVerification? CheckHeader(JournalDatabase database)
    {
        if (!database.HasAnyTable() || database.ReadApplicationId() != JournalSchema.ApplicationId)
        {
            return Failure(ErrorCodes.NotAJournal, firstBadSeq: null, "The database is not an AG1 Sharp journal.");
        }

        int version = database.ReadUserVersion();
        if (version > JournalSchema.Version)
        {
            return Failure(ErrorCodes.JournalSchemaTooNew, firstBadSeq: null, $"The journal has a schema version newer than {JournalSchema.Version}.");
        }

        if (version < 1)
        {
            return Failure(ErrorCodes.NotAJournal, firstBadSeq: null, "The journal has no valid schema version.");
        }

        if (version < JournalSchema.Version)
        {
            return Failure(
                ErrorCodes.JournalSchemaTooOld,
                firstBadSeq: null,
                $"The journal has schema version {version}; this build verifies version {JournalSchema.Version}. Opening it for writing once upgrades it.");
        }

        return database.QuickCheck()
            ? null
            : Failure(ErrorCodes.QuickCheckFailed, firstBadSeq: null, "SQLite reports that the journal file is damaged.");
    }

    /// <summary>Checks every event in order and feeds it to the rebuilder; stops at the first failure.</summary>
    private static Walk WalkEvents(JournalTables tables, ProjectionRebuilder rebuilder, CancellationToken cancellationToken)
    {
        var streamVersions = new Dictionary<string, long>(StringComparer.Ordinal);
        long expectedSeq = 1;
        Sha256Digest previous = Sha256Digest.Zero;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<StoredEvent> page = tables.Events.Read(expectedSeq, PageSize);
            foreach (StoredEvent row in page)
            {
                if (CheckEvent(row, expectedSeq, previous, streamVersions, rebuilder) is { } failure)
                {
                    return new Walk(expectedSeq - 1, previous, failure);
                }

                previous = new Sha256Digest(row.Hash);
                expectedSeq++;
            }

            if (page.Count < PageSize)
            {
                return new Walk(expectedSeq - 1, previous, Failure: null);
            }
        }
    }

    /// <summary>Checks one event in order - its link in the chain, its stream sequence, its rule - and feeds it to the rebuilder; null when it is sound.</summary>
    internal static EventFailure? CheckEvent(
        StoredEvent row,
        long expectedSeq,
        Sha256Digest previous,
        Dictionary<string, long> streamVersions,
        ProjectionRebuilder rebuilder)
    {
        var seq = new Seq(expectedSeq);
        if (ChainWalker.Check(row, expectedSeq, previous) is { } problem)
        {
            return new EventFailure(ErrorCodes.HashChainBroken, seq, $"Sequence {expectedSeq}: {problem}.");
        }

        long streamVersion = streamVersions.GetValueOrDefault(row.Stream) + 1;
        if (row.StreamSeq != streamVersion)
        {
            return new EventFailure(ErrorCodes.HashChainBroken, seq, $"Sequence {expectedSeq}: stream_seq is {row.StreamSeq}, expected {streamVersion}.");
        }

        streamVersions[row.Stream] = streamVersion;
        try
        {
            rebuilder.Apply(row);
            return null;
        }
        catch (Ag1Exception error)
        {
            return new EventFailure(error.Code, seq, $"Sequence {expectedSeq}: {error.Message}");
        }
    }

    /// <summary>Checks every indexed blob against its digest and lists blob files that have no index row.</summary>
    private static JournalVerification CheckBlobs(JournalPaths paths, JournalTables tables, JournalVerification summary, CancellationToken cancellationToken)
    {
        List<(Sha256Digest Digest, long Size)> indexed = tables.Blobs.ListAll();
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach ((Sha256Digest digest, long size) in indexed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = paths.BlobFile(digest);
            known.Add(path);
            if (DescribeBlobProblem(path, digest, size) is { } problem)
            {
                return summary with { IsValid = false, BlobCount = indexed.Count, FailureCode = ErrorCodes.BlobDigestMismatch, Detail = $"Blob {digest}: {problem}." };
            }
        }

        string[] orphans = Directory.Exists(paths.Blobs)
            ? [.. Directory.EnumerateFiles(paths.Blobs, "*", SearchOption.AllDirectories)
                .Where(path => !known.Contains(path))
                .Select(path => Path.GetRelativePath(paths.Blobs, path))
                .Order(StringComparer.Ordinal)]
            : [];
        return summary with { BlobCount = indexed.Count, OrphanBlobs = orphans };
    }

    private static string? DescribeBlobProblem(string path, Sha256Digest digest, long size)
    {
        if (!File.Exists(path))
        {
            return "the file is missing";
        }

        using FileStream file = File.OpenRead(path);
        if (file.Length != size)
        {
            return $"the file is {file.Length} bytes but the index says {size}";
        }

        return new Sha256Digest(SHA256.HashData(file)) == digest ? null : "the content does not hash to its name";
    }

    private static JournalVerification Failure(ErrorCode code, Seq? firstBadSeq, string detail) =>
        new(IsValid: false, EventCount: 0, Seq.None, default, BlobCount: 0, OrphanBlobs: [])
        {
            FailureCode = code,
            FirstBadSeq = firstBadSeq,
            Detail = detail,
        };

    /// <summary>Why one event is not sound.</summary>
    internal sealed record EventFailure(ErrorCode Code, Seq Seq, string Detail);

    private sealed record Walk(long Count, Sha256Digest LastHash, EventFailure? Failure);
}
