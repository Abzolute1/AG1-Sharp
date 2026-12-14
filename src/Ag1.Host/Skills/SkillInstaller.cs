using Ag1.Domain.Errors;

namespace Ag1.Host.Skills;

/// <summary>
/// Copies a skill's folder into AG1's store (skills of 2026-12-10): it is read whole first, refused if AG1 cannot use it, copied into a
/// folder of the store's own, read again there, and moved into place under the skill's name only when the copy has the digest the
/// original had. A skill is never enabled by being installed.
/// </summary>
internal static class SkillInstaller
{
    /// <summary>Installs the skill at <paramref name="path"/> into <paramref name="store"/> and returns it as <paramref name="state"/> sees it.</summary>
    /// <exception cref="Ag1Exception">It is not a skill AG1 can use, the store has one of its name and it is not to be replaced, or it changed while it was copied.</exception>
    public static SkillEntry Install(string store, string path, bool replace, Func<SkillFolder, SkillEntry> state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            throw new Ag1Exception(ErrorCodes.SkillRefused, "Give the skill's folder, or its SKILL.md, as a full path.");
        }

        string folder = Path.GetFullPath(string.Equals(Path.GetFileName(path), SkillFolderScan.MainFile, StringComparison.OrdinalIgnoreCase) && File.Exists(path) ? Path.GetDirectoryName(path)! : path).TrimEnd('\\', '/');
        string root = Path.GetFullPath(store).TrimEnd('\\', '/');
        if (folder.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || string.Equals(folder, root, StringComparison.OrdinalIgnoreCase))
        {
            throw new Ag1Exception(ErrorCodes.SkillRefused, "That folder is in AG1's store already; enable it with 'ag1s skill enable'.");
        }

        SkillFolder source = SkillFolderScan.Read(folder);
        if (source.Problem is { } problem || source.Skill is null)
        {
            throw new Ag1Exception(ErrorCodes.SkillUnusable, $"{folder} cannot be installed as a skill: {source.Problem}.");
        }

        string name = source.Skill.Name;
        string target = Path.Combine(root, name);
        if (Directory.Exists(target) && !replace)
        {
            throw new Ag1Exception(ErrorCodes.SkillRefused, $"A skill named {name} is installed already; install with replace to put this one in its place.");
        }

        Directory.CreateDirectory(root);
        string staging = Path.Combine(root, "." + name + "-" + System.Security.Cryptography.RandomNumberGenerator.GetHexString(8, lowercase: true));
        try
        {
            foreach (Kernel.Skills.SkillFile file in source.Files)
            {
                string to = Path.Combine(staging, file.Path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(Path.Combine(folder, file.Path.Replace('/', Path.DirectorySeparatorChar)), to);
            }

            if (!string.Equals(SkillFolderScan.Read(staging).Digest, source.Digest, StringComparison.Ordinal))
            {
                throw new Ag1Exception(ErrorCodes.SkillRefused, $"{folder} changed while it was being copied; install it again.");
            }

            if (Directory.Exists(target))
            {
                Directory.Delete(target, recursive: true);
            }

            Directory.Move(staging, target);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }

        return state(SkillFolderScan.Read(target));
    }
}
