using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Paths;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// <c>detect</c> (P4.4 contract 8; plan revision 40, C1): which verifier markers lie at the workspace root, the script
/// names of the root <c>package.json</c>, and the direct children of the root holding <c>CMakeCache.txt</c>. Internal:
/// reached only through the contained read-only operation <c>verify.detect</c>. Everything is read through the
/// workspace handle.
/// </summary>
internal sealed class DetectTool : ITool
{
    /// <summary>The root file names a profile's marker matches: exact names and three extensions.</summary>
    public static readonly string[] Names = ["package.json", "Cargo.toml", "go.mod", "pyproject.toml", "pytest.ini", "setup.cfg", "CMakeLists.txt"];

    public static readonly string[] Extensions = [".sln", ".slnx", ".csproj"];

    private const string Package = "package.json";
    private const string CmakeCache = "CMakeCache.txt";
    private const string VerifyFile = ".ag1s/verify.json";
    private const int MaxVerifyFileBytes = 64 * 1024;

    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private const int MaxPackageBytes = 1024 * 1024;

    public string Name => ToolNames.Detect;

    public async ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        IReadOnlyList<WorkspaceEntry> root = context.Workspace.List(null);
        string[] markers = [.. root
            .Where(static entry => !entry.IsDirectory && !entry.IsReparsePoint)
            .Select(static entry => entry.Name)
            .Where(static name => Names.Contains(name, StringComparer.OrdinalIgnoreCase) || Extensions.Any(extension => name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))];
        IReadOnlyList<string> scripts = markers.Contains(Package, StringComparer.OrdinalIgnoreCase) ? await ScriptsAsync(context.Workspace, cancellationToken).ConfigureAwait(false) : [];
        string[] cmake = [.. root
            .Where(static entry => entry.IsDirectory && !entry.IsReparsePoint)
            .Where(entry => Holds(context.Workspace, entry.Name))
            .Select(static entry => entry.Name)];
        VerifyFileData? verify = await VerifyFileAsync(context.Workspace, cancellationToken).ConfigureAwait(false);

        // The ignore rules in force, which a goal pins with its verifiers (audit G1): an ignore file that cannot be used
        // refuses the detection, as it refuses every revision.
        string ignore = await Revision.IgnoreRules.FingerprintAsync(context.Workspace, Revision.SourceLimits.Contract, cancellationToken).ConfigureAwait(false);
        return ToolOutcome.Read(new DetectData(markers, scripts, cmake, verify, ignore));
    }

    /// <summary>
    /// <c>.ag1s/verify.json</c> (plan revision 42, R9): null when there is none; otherwise its size and, when it is at
    /// most 64 KiB of UTF-8, its digest and text. A file that cannot be opened through the handle (a link, a
    /// directory) is reported with why, never passed over: a configuration that cannot be read is not an absent one.
    /// </summary>
    private static async Task<VerifyFileData?> VerifyFileAsync(WorkspaceHandle workspace, CancellationToken cancellationToken)
    {
        FileStream file;
        try
        {
            file = workspace.OpenRead(VerifyFile);
        }
        catch (WorkspacePathException absent) when (absent.Code == ErrorCodes.PathNotFound)
        {
            return null;
        }
        catch (Exception unreadable) when (unreadable is WorkspacePathException or IOException or UnauthorizedAccessException)
        {
            return new VerifyFileData(0, null, null, "it could not be read: " + unreadable.Message);
        }

        await using (file.ConfigureAwait(false))
        {
            if (file.Length > MaxVerifyFileBytes)
            {
                return new VerifyFileData(file.Length, null, null, $"it is larger than {MaxVerifyFileBytes} bytes");
            }

            byte[] content = new byte[file.Length];
            await file.ReadExactlyAsync(content, cancellationToken).ConfigureAwait(false);
            string sha256 = Convert.ToHexStringLower(SHA256.HashData(content));
            try
            {
                return new VerifyFileData(content.Length, sha256, Strict.GetString(content), null);
            }
            catch (DecoderFallbackException)
            {
                return new VerifyFileData(content.Length, sha256, null, "it is not UTF-8 text");
            }
        }
    }

    /// <summary>The script names of the root <c>package.json</c>; none when it is not a JSON object with a <c>scripts</c> object.</summary>
    private static async Task<IReadOnlyList<string>> ScriptsAsync(WorkspaceHandle workspace, CancellationToken cancellationToken)
    {
        FileStream file = workspace.OpenRead(Package);
        await using (file.ConfigureAwait(false))
        {
            if (file.Length > MaxPackageBytes)
            {
                return [];
            }

            try
            {
                using JsonDocument package = await JsonDocument.ParseAsync(file, cancellationToken: cancellationToken).ConfigureAwait(false);
                return package.RootElement.ValueKind == JsonValueKind.Object && package.RootElement.TryGetProperty("scripts", out JsonElement scripts) && scripts.ValueKind == JsonValueKind.Object
                    ? [.. scripts.EnumerateObject().Select(static script => script.Name)]
                    : [];
            }
            catch (JsonException)
            {
                return [];
            }
        }
    }

    private static bool Holds(WorkspaceHandle workspace, string directory)
    {
        try
        {
            return workspace.List(directory).Any(static entry => !entry.IsDirectory && string.Equals(entry.Name, CmakeCache, StringComparison.OrdinalIgnoreCase));
        }
        catch (WorkspacePathException)
        {
            // A child that cannot be listed holds no cache this detection can use.
            return false;
        }
    }
}
