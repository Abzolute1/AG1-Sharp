using System.Globalization;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Verification;

/// <summary>
/// Checks the links of the hash chain (design spec §7.3.1): sequence numbers are gap-free, each payload matches
/// its digest, each event names the hash of the one before it, and each event's hash is the hash of its own row.
/// </summary>
internal static class ChainWalker
{
    private const int PageSize = 2048;

    /// <summary>Returns why <paramref name="row"/> is not a valid link, or null when it is.</summary>
    /// <param name="row">The stored event.</param>
    /// <param name="expectedSeq">The sequence number this row must have.</param>
    /// <param name="expectedPrevious">The hash of the previous event, or null when it is not known.</param>
    public static string? Check(StoredEvent row, long expectedSeq, Sha256Digest? expectedPrevious)
    {
        if (row.Seq != expectedSeq)
        {
            return string.Create(CultureInfo.InvariantCulture, $"expected sequence {expectedSeq} but found {row.Seq}");
        }

        if (row.PayloadSha256.Length != Sha256Digest.ByteLength
            || row.PrevHash.Length != Sha256Digest.ByteLength
            || row.Hash.Length != Sha256Digest.ByteLength)
        {
            return "a digest column is not 32 bytes";
        }

        if (Sha256Digest.Compute(row.Payload) != new Sha256Digest(row.PayloadSha256))
        {
            return "the payload does not match payload_sha256";
        }

        if (expectedPrevious is { } previous && new Sha256Digest(row.PrevHash) != previous)
        {
            return "prev_hash is not the hash of the previous event";
        }

        if (!StreamId.TryParse(row.Stream, out _))
        {
            return "the stream id is malformed";
        }

        return row.ComputeHash() == new Sha256Digest(row.Hash) ? null : "the hash does not match the event";
    }

    /// <summary>
    /// Checks every event from <paramref name="fromSeq"/> to the head and that the head recorded in <c>meta</c>
    /// is the last event.
    /// </summary>
    /// <exception cref="JournalException"><see cref="ErrorCodes.HashChainBroken"/>, naming the first bad sequence number.</exception>
    public static void RequireIntactTail(EventTable events, long fromSeq, Seq headSeq, Sha256Digest headHash)
    {
        long expectedSeq = fromSeq;
        Sha256Digest? previous = fromSeq == 1 ? Sha256Digest.Zero : null;
        Sha256Digest last = headHash;
        bool sawAny = false;
        while (true)
        {
            List<StoredEvent> page = events.Read(expectedSeq, PageSize);
            foreach (StoredEvent row in page)
            {
                if (Check(row, expectedSeq, previous) is { } problem)
                {
                    throw Broken(expectedSeq, problem);
                }

                last = new Sha256Digest(row.Hash);
                previous = last;
                expectedSeq++;
                sawAny = true;
            }

            if (page.Count < PageSize)
            {
                break;
            }
        }

        long lastSeq = expectedSeq - 1;
        bool emptyJournal = headSeq.Value == 0 && !sawAny && headHash.IsZero;
        if (!emptyJournal && (lastSeq != headSeq.Value || last != headHash))
        {
            throw Broken(Math.Max(lastSeq, 1), "the recorded head is not the last event");
        }
    }

    private static JournalException Broken(long seq, string problem) => new(
        ErrorCodes.HashChainBroken,
        string.Create(CultureInfo.InvariantCulture, $"The journal's hash chain is broken at sequence {seq}: {problem}."));
}
