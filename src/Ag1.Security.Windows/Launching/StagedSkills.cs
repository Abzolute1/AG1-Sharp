using System.Security.Cryptography;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Profiles;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// A session's skills as its sandbox reads them (skills of 2026-12-10). The Host copies the folder of each skill a session is given into
/// the session's own directory, <c>skills-staged\&lt;name&gt;</c>, checks every file against the digest the owner enabled it with, and
/// writes a manifest beside it. The session's tier containers (T1, T2 and T3, never the verifiers') may read and run what is there, and
/// write nothing: the one access entry is read-and-execute on <c>skills-staged</c>, for the scratch capability of each, which no other
/// session's containers hold. So <c>${CLAUDE_SKILL_DIR}</c> is one absolute folder, the same in every container of the session, whose
/// files are as they were enabled for as long as the session runs; the store itself is never reachable from a sandbox.
/// </summary>
public static class StagedSkills
{
    /// <summary>What a skill's manifest is named after: <c>&lt;name&gt;.files</c> beside its staged folder.</summary>
    public const string ManifestSuffix = ".files";

    /// <summary>The name of the folder of a session's directory where the Host stages skills.</summary>
    public const string FolderName = "skills-staged";

    private static readonly (ContainmentTier Tier, ContainerRole Role)[] Readers =
        [(ContainmentTier.ReadOnly, ContainerRole.Tier), (ContainmentTier.Write, ContainerRole.Tier), (ContainmentTier.WriteNet, ContainerRole.Tier)];

    /// <summary>The folder of <paramref name="sessionDirectory"/> where the Host stages skills.</summary>
    public static string StagedRoot(string sessionDirectory) => Path.Combine(sessionDirectory, FolderName);

    /// <summary>
    /// Creates the staging folder of <paramref name="sessionId"/>, whose directory is <paramref name="sessionDirectory"/>, and gives its tier
    /// containers read-and-execute on it, inherited by everything staged there; returns the folder.
    /// </summary>
    public static string Ensure(string sessionDirectory, SessionId sessionId)
    {
        string root = StagedRoot(sessionDirectory);
        Directory.CreateDirectory(root);
        (string Sid, System.Security.AccessControl.FileSystemRights Rights)[] missing =
            [.. Readers.Select(reader => CapabilitySids.Derive(CapabilityNames.SessionScratch(sessionId, reader.Tier, reader.Role)))
                .Where(sid => !DirectoryAcl.HasEntry(root, sid))
                .Select(static sid => (sid, DirectoryAcl.ReadAndExecute))];
        if (missing.Length > 0)
        {
            DirectoryAcl.Grant(root, missing);
        }

        return root;
    }

    /// <summary>The manifest of a staged skill: one line per file, its SHA-256 in hex, a tab, its path with forward slashes.</summary>
    public static IReadOnlyList<(string Sha256, string Path)> Read(string manifest) =>
        [.. File.ReadAllLines(manifest).Where(static line => line.Length > 65 && line[64] == '\t')
            .Select(static line => (line[..64], line[65..].Replace('/', Path.DirectorySeparatorChar)))
            .Where(static file => !Path.IsPathRooted(file.Item2) && !file.Item2.Split(Path.DirectorySeparatorChar).Contains(".."))];

    /// <summary>Whether <paramref name="folder"/> holds exactly the files of the manifest, each with its SHA-256.</summary>
    public static bool Matches(string folder, IReadOnlyList<(string Sha256, string Path)> files)
    {
        if (!Directory.Exists(folder) || Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Length != files.Count)
        {
            return false;
        }

        foreach ((string sha256, string path) in files)
        {
            string file = Path.Combine(folder, path);
            if (!File.Exists(file) || !string.Equals(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file))), sha256, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
