using System.Text;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Skills;

/// <summary>
/// The digest of a skill's folder (skills of 2026-12-10): SHA-256 over each file's path and digest, in the ordinal order of the paths, so
/// any file added, removed, renamed or changed gives another. A skill is served only while its folder has the digest it was enabled
/// with; this is what stops a command that ran with the owner's full rights from rewriting a skill so that the change persists into
/// later sessions: the rewritten skill is not served until the owner, shown which files changed, enables it again.
/// </summary>
public static class SkillDigest
{
    /// <summary>The digest of a folder that holds <paramref name="files"/>, as <c>sha256:</c> and 64 lower-case hex digits.</summary>
    public static string Of(IEnumerable<SkillFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var text = new StringBuilder();
        foreach (SkillFile file in files.OrderBy(static file => file.Path, StringComparer.Ordinal))
        {
            text.Append(file.Path).Append('\0').Append(file.Sha256).Append('\n');
        }

        return Sha256Digest.Compute(Encoding.UTF8.GetBytes(text.ToString())).ToString();
    }

    /// <summary>The paths that differ between the files a skill was enabled with and those it has now: added, removed or changed, in order.</summary>
    public static IReadOnlyList<string> Changed(IReadOnlyList<SkillFile> enabled, IReadOnlyList<SkillFile> now)
    {
        ArgumentNullException.ThrowIfNull(enabled);
        ArgumentNullException.ThrowIfNull(now);
        Dictionary<string, string> before = enabled.ToDictionary(static file => file.Path, static file => file.Sha256, StringComparer.Ordinal);
        Dictionary<string, string> after = now.ToDictionary(static file => file.Path, static file => file.Sha256, StringComparer.Ordinal);
        return [.. before.Keys.Union(after.Keys, StringComparer.Ordinal)
            .Where(path => !string.Equals(before.GetValueOrDefault(path), after.GetValueOrDefault(path), StringComparison.Ordinal))
            .Select(path => path + (before.ContainsKey(path) ? after.ContainsKey(path) ? " (changed)" : " (removed)" : " (added)"))
            .Order(StringComparer.Ordinal)];
    }
}
