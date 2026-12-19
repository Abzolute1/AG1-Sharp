using Ag1.Probe.Run;

namespace Ag1.Probe.Tests.Support;

/// <summary>
/// The host reads all three timestamps together when the probe flushes the W5 result, after its handle
/// has closed. A later reader on an access-tracking volume can advance LastAccessTime during other rows.
/// </summary>
internal sealed record ProbeTimes(bool Created, bool Accessed, bool Written)
{
    public static ProbeTimes Observe(string path)
    {
        var file = new FileInfo(path);
        file.Refresh();
        if (!file.Exists)
        {
            throw new InvalidOperationException("The W5 target was missing when the probe reported its result.");
        }

        return new ProbeTimes(
            file.CreationTimeUtc == WriteProbes.FixedTime,
            file.LastAccessTimeUtc == WriteProbes.FixedTime,
            file.LastWriteTimeUtc == WriteProbes.FixedTime);
    }

    public bool Matches(bool reported) => Created == reported && Accessed == reported && Written == reported;
}
