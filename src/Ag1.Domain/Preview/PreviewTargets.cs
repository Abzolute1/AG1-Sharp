using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Domain.Preview;

/// <summary>
/// What an <c>open</c> may name (design spec P9.0, plan revision 167): a file of the session's folder, by its path below the folder, or
/// the address of a job of the session listening on this computer's loopback, <c>http://localhost:PORT</c>, <c>http://127.0.0.1:PORT</c> or
/// <c>http://[::1]:PORT</c>, with a port given. Nothing else: no other host, no <c>file:</c>, no path outside the folder.
/// </summary>
public static class PreviewTargets
{
    /// <summary>Whether <paramref name="target"/> is a loopback address with a port; <paramref name="destination"/> is it then.</summary>
    public static bool IsLoopbackAddress(string? target, out EgressDestination destination)
    {
        destination = null!;
        if (target is null || !(target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            || !EgressDestination.TryParse(target, out EgressDestination parsed) || parsed.Port is < 1 or > 65_535)
        {
            return false;
        }

        // The port must be written out: http://localhost alone is port 80, which no job of a session was seen to open.
        string afterScheme = target[(target.IndexOf("://", StringComparison.Ordinal) + 3)..];
        string authority = afterScheme.Split('/', '?', '#')[0];
        bool portGiven = authority.LastIndexOf(':') > authority.LastIndexOf(']');
        destination = parsed;
        return portGiven && parsed.Host is "localhost" or "127.0.0.1" or "[::1]";
    }

    /// <summary>
    /// The file or folder of the session's folder <paramref name="target"/> names, or null when it names none in a form the folder allows.
    /// A folder may be written with a slash at its end, such as <c>mockups/</c> (P9.0b).
    /// </summary>
    public static WorkspacePath? FileOf(string? target)
    {
        string? path = target?.Replace('\\', '/').Trim('/');
        return WorkspacePath.TryParse(path, out WorkspacePath? parsed, out _) ? parsed : null;
    }

    /// <summary>Whether <paramref name="target"/> is written as a folder, with a slash at its end (P9.0b).</summary>
    public static bool IsFolder(string? target) => target is { Length: > 1 } && (target.EndsWith('/') || target.EndsWith('\\'));
}
