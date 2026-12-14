using System.Globalization;
using System.Text;
using Ag1.Domain.Ids;
using Ag1.Kernel.Skills;
using Ag1.Security.Windows.Launching;

namespace Ag1.Host.Skills;

/// <summary>
/// A skill's whole folder for a session's sandbox (skills of 2026-12-10): its scripts, references, assets and anything else it holds. When
/// the session is given a skill's instructions, the Host copies the folder, as it was hashed when the owner enabled it, into the session's
/// own directory, checks every file against its digest and writes the manifest; the session's tier containers read it there and write
/// nothing (<see cref="StagedSkills"/>). That absolute folder is what <c>${CLAUDE_SKILL_DIR}</c> becomes. A session stages at most
/// <see cref="MaxFiles"/> files and <see cref="MaxBytes"/> bytes in all; a skill is at most 500 files and 8 MiB by itself; one that does
/// not fit is refused whole, with its reason.
/// </summary>
internal static class SkillStaging
{
    /// <summary>The most files a session stages.</summary>
    public const int MaxFiles = 2_000;

    /// <summary>The most bytes a session stages: 32 MiB.</summary>
    public const long MaxBytes = 32L * 1024 * 1024;

    /// <summary>
    /// Stages <paramref name="folder"/> for <paramref name="session"/>, but for what does not reach the model (<see cref="SkillFolderRule"/>);
    /// returns what <c>${CLAUDE_SKILL_DIR}</c> becomes, or, when the session has staged as much as it may or a file is not as it was hashed,
    /// why the skill cannot be given, so that it is refused whole rather than given without its folder.
    /// </summary>
    public static (string? Directory, string? Refusal) Stage(string dataDirectory, SessionId session, SkillFolder folder) =>
        Stage(dataDirectory, session, folder, MaxFiles, MaxBytes);

    /// <summary><see cref="Stage(string, SessionId, SkillFolder)"/> within the limits <paramref name="maxFiles"/> and <paramref name="maxBytes"/>.</summary>
    internal static (string? Directory, string? Refusal) Stage(string dataDirectory, SessionId session, SkillFolder folder, int maxFiles, long maxBytes)
    {
        ArgumentNullException.ThrowIfNull(folder);
        string sessionDirectory = Path.Combine(dataDirectory, "sessions", session.ToString());
        string staged = StagedSkills.Ensure(sessionDirectory, session);
        string name = folder.Name!;
        string target = Path.Combine(staged, name);
        string manifest = target + StagedSkills.ManifestSuffix;
        SkillFile[] files = [.. folder.Files.Where(static file => SkillFolderRule.Reaches(file.Path))];
        string lines = Manifest(files);
        if (!(File.Exists(manifest) && string.Equals(File.ReadAllText(manifest), lines, StringComparison.Ordinal) && StagedSkills.Matches(target, StagedSkills.Read(manifest))))
        {
            if (!Fits(staged, name, files, maxFiles, maxBytes))
            {
                return (null, string.Create(CultureInfo.InvariantCulture, $"its folder, {files.Length:N0} files and {files.Sum(static file => file.Bytes):N0} bytes, with the skills this session already has would be more than a session's sandbox is given: {maxFiles:N0} files and {maxBytes:N0} bytes in all"));
            }

            if (!Copy(folder.Path, files, target))
            {
                return (null, "a file of its folder changed while it was copied for this session");
            }

            File.WriteAllText(manifest, lines);
        }

        return (target, null);
    }

    /// <summary>The manifest of <paramref name="files"/>: a line per file, its SHA-256 in hex, a tab, its path.</summary>
    private static string Manifest(IReadOnlyList<SkillFile> files)
    {
        var text = new StringBuilder();
        foreach (SkillFile file in files)
        {
            text.Append(file.Sha256["sha256:".Length..]).Append('\t').Append(file.Path).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>Whether the skill fits what the session has staged of other skills.</summary>
    private static bool Fits(string staged, string name, SkillFile[] files, int maxFiles, long maxBytes)
    {
        long bytes = files.Sum(static file => file.Bytes);
        int count = files.Length;
        if (System.IO.Directory.Exists(staged))
        {
            foreach (string other in System.IO.Directory.GetDirectories(staged).Where(other => !string.Equals(Path.GetFileName(other), name, StringComparison.Ordinal)))
            {
                FileInfo[] held = new DirectoryInfo(other).GetFiles("*", SearchOption.AllDirectories);
                bytes += held.Sum(static file => file.Length);
                count += held.Length;
            }
        }

        return bytes <= maxBytes && count <= maxFiles;
    }

    /// <summary>Copies the folder's files to <paramref name="target"/>, each checked against the digest it was hashed with.</summary>
    private static bool Copy(string folder, SkillFile[] files, string target)
    {
        if (System.IO.Directory.Exists(target))
        {
            System.IO.Directory.Delete(target, recursive: true);
        }

        foreach (SkillFile file in files)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(folder, file.Path.Replace('/', Path.DirectorySeparatorChar)));
            if (!string.Equals(Domain.Primitives.Sha256Digest.Compute(bytes).ToString(), file.Sha256, StringComparison.Ordinal))
            {
                if (System.IO.Directory.Exists(target))
                {
                    System.IO.Directory.Delete(target, recursive: true);
                }

                return false;
            }

            string to = Path.Combine(target, file.Path.Replace('/', Path.DirectorySeparatorChar));
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.WriteAllBytes(to, bytes);
        }

        return true;
    }
}
