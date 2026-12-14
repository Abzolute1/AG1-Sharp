using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Secrets;

namespace Ag1.Host.Logging;

/// <summary>
/// <c>logs\last-start-error.txt</c> (audit 2026-12-02, P4): why the last start of the Host failed, in one redacted paragraph, for the
/// client that started it to show instead of waiting and guessing. A Host that starts removes it, so what is there is never stale.
/// </summary>
internal static class StartError
{
    /// <summary>The longest text kept, in characters.</summary>
    private const int MaxText = 2_000;

    /// <summary>Writes why the Host did not start; nothing when the folder cannot be written.</summary>
    public static void Write(string dataDirectory, string why, Redactor redactor, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(time);
        string text = redactor.Redact(why.Length > MaxText ? why[..MaxText] + "…" : why);
        try
        {
            string folder = HostEnvironment.LogDirectory(dataDirectory);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, HostEnvironment.StartErrorFileName), text + "\n(at " + time.GetUtcNow().ToString("u", CultureInfo.InvariantCulture) + ")\n");
        }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
        {
            // The client then reports that the Host did not answer, and where its log is.
        }
    }

    /// <summary>Removes what an earlier failed start left: this start did not fail.</summary>
    public static void Clear(string dataDirectory)
    {
        try
        {
            File.Delete(Path.Combine(HostEnvironment.LogDirectory(dataDirectory), HostEnvironment.StartErrorFileName));
        }
        catch (Exception kept) when (kept is IOException or UnauthorizedAccessException)
        {
            // A client reads it only when it was written after the start it waits for.
        }
    }
}
