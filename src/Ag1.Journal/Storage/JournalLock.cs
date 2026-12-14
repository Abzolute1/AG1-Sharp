using System.Globalization;
using System.Text;
using Ag1.Domain.Errors;

namespace Ag1.Journal.Storage;

/// <summary>
/// The single-writer lock: <c>journal.lock</c> held open with no sharing for the writer's whole lifetime
/// (design spec §7.4 step 1). The operating system releases it if the process dies, so a crash never leaves
/// the journal locked; the epoch, not this file, is what fences a writer that is merely slow.
/// </summary>
internal sealed class JournalLock : IDisposable
{
    private readonly FileStream _stream;

    private JournalLock(FileStream stream) => _stream = stream;

    /// <summary>Takes the lock or fails at once.</summary>
    /// <exception cref="JournalException"><see cref="ErrorCodes.JournalLocked"/>: another writer holds the journal.</exception>
    public static JournalLock Acquire(JournalPaths paths, int hostPid)
    {
        Directory.CreateDirectory(paths.Directory);
        try
        {
            var stream = new FileStream(paths.Lock, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            stream.SetLength(0);
            stream.Write(Encoding.ASCII.GetBytes(hostPid.ToString(CultureInfo.InvariantCulture)));
            stream.Flush();
            return new JournalLock(stream);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new JournalException(ErrorCodes.JournalLocked, $"Another process is writing the journal at '{paths.Directory}'.", error);
        }
    }

    public void Dispose() => _stream.Dispose();
}
