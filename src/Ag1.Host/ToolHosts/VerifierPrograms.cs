using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Launching;

namespace Ag1.Host.ToolHosts;

/// <summary>
/// The programs verifiers run (P4.4 contract 8; plan revision 40, C2), resolved only inside the active toolchain
/// grants, never on the user's <c>PATH</c>: what a contained process may run is what the owner granted. Each is
/// pinned as an interpreter is (§7.8 step 1, S-P3-12) and named <c>program:&lt;file name&gt;</c>, a name <c>shell</c>
/// cannot ask for. A program found in no granted toolchain is simply absent, and its verifier is unavailable.
/// </summary>
internal static class VerifierPrograms
{
    /// <summary>The prefix of a program's name among the pinned interpreters.</summary>
    public const string Prefix = "program:";

    /// <summary>The files verifiers start, by the names contract 8's profiles run.</summary>
    public static readonly string[] Files = ["dotnet.exe", "npm.cmd", "cargo.exe", "go.exe", "python.exe", "cmake.exe", "ctest.exe"];

    /// <summary>
    /// Each program found in a granted toolchain directory or its <c>bin</c>, <c>cmd</c> or <c>Scripts</c>, in the order the grants are listed; the
    /// first of a name that can be pinned is the one pinned. A file that cannot be pinned (reached through a link, or
    /// held open by a writer) is passed over, so a program no grant holds pinnable is absent and never fails admission.
    /// </summary>
    public static IReadOnlyList<InterpreterIdentity> Resolve(IReadOnlyList<ToolchainGrant> toolchains) => Resolve(toolchains, Files);

    /// <summary>
    /// The same for <paramref name="files"/>, the bare names a <c>.ag1s/verify.json</c> verifier runs (plan revision 45,
    /// R11); a name that is not a bare file name ending in <c>.exe</c> or <c>.cmd</c> is never looked for.
    /// </summary>
    public static IReadOnlyList<InterpreterIdentity> Resolve(IReadOnlyList<ToolchainGrant> toolchains, IEnumerable<string> files)
    {
        var found = new List<InterpreterIdentity>();
        foreach (string file in files.Where(IsProgramName).Distinct(StringComparer.Ordinal))
        {
            foreach (ToolchainGrant toolchain in toolchains)
            {
                // The directories the grant puts on the contained search path, so that a verifier runs what a command
                // would find (audit 2026-12-02, C4): the root, then its bin, cmd and Scripts; none for a package cache.
                string? path = ToolchainLayout.SearchDirectories(toolchain.Path, ToolchainLayout.RoleOf(toolchain.Path))
                    .Select(directory => Path.Combine(directory, file))
                    .FirstOrDefault(File.Exists);
                if (path is null)
                {
                    continue;
                }

                if (Pin(file, path) is { } identity)
                {
                    found.Add(identity);
                    break;
                }
            }
        }

        return found;
    }

    /// <summary>Whether <paramref name="name"/> is a bare file name ending in <c>.exe</c> or <c>.cmd</c>, no longer than 255.</summary>
    public static bool IsProgramName(string name) =>
        name.Length is > 4 and <= 255
        && name.IndexOfAny(['/', '\\', ':', '\0']) < 0
        && !name.StartsWith('.')
        && (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase));

    private static InterpreterIdentity? Pin(string file, string path)
    {
        try
        {
            using PinnedExecutable pinned = PinnedExecutable.Pin(path);
            return new InterpreterIdentity(Prefix + file, pinned.Path, pinned.Sha256, pinned.VolumeSerial, pinned.FileIdHex, pinned.Size);
        }
        catch (ContainmentException)
        {
            return null;
        }
    }
}
