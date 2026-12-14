using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Writing;

/// <summary>Why a <see cref="JournalWriter"/> does not write, as its callers are told (audit J1, J4).</summary>
internal static class WriterFaults
{
    /// <summary>
    /// The fault of a writer that serves its journal read-only after <paramref name="reason"/>: an integrity failure becomes
    /// <see cref="ErrorCodes.JournalReadOnly"/>, whose message says what is wrong and how to repair it, and is never retried;
    /// a storage failure stays itself, which a reopen may overcome.
    /// </summary>
    public static JournalException ReadOnly(JournalException reason, JournalPaths paths)
    {
        if (reason.Class != ErrorClass.Integrity || reason.Code == ErrorCodes.JournalReadOnly)
        {
            return reason;
        }

        string repair = reason.Code == ErrorCodes.JournalSchemaTooNew
            ? "A newer AG1 Sharp wrote it: install that version again to go on writing."
            : $"To repair it, stop AG1 Sharp and run: ag1s-journal salvage \"{paths.Directory}\". It keeps the damaged file and rebuilds the journal from its events up to the first damaged one.";
        return new JournalException(
            ErrorCodes.JournalReadOnly,
            $"The journal is read-only: your history can be read, but nothing new can be saved. {reason.Code}: {reason.Message} {repair}",
            reason);
    }

    /// <summary>The answer to a write queued for an epoch whose storage failed, which the epoch after it never writes.</summary>
    public static JournalException Stale(Epoch current) => new(
        ErrorCodes.JournalStorageFailure,
        $"The request was queued for a journal epoch whose storage failed; the journal has since opened epoch {current}. Nothing of it was written.");

    /// <summary>Why a reopen failed with something other than the journal's own error.</summary>
    public static JournalException NotReopened(Exception error) => new(
        ErrorCodes.JournalStorageFailure,
        $"The journal could not be opened again ({error.GetType().Name}: {error.Message}).",
        error);

    /// <summary>A write that reaches a writer with no open epoch and no recorded reason; the journal task never makes one.</summary>
    public static JournalException NotOpen() => new(ErrorCodes.JournalStorageFailure, "The journal is not open for writing.");
}
