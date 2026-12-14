using System.Globalization;
using System.Security.Cryptography;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Host.ToolHosts;

namespace Ag1.Host.Tests.ToolHosts;

/// <summary>
/// The interpreters of <c>shell</c> are pinned as design spec §7.8 step 1 pins an executable (revision 19,
/// S-P3-12): each identity carries the file's digest, volume serial, file id and size, read from the pinned handle.
/// PowerShell 7 is offered as <c>pwsh</c> exactly when it is installed in Program Files (audit T7).
/// </summary>
public sealed class InterpretersTests
{
    [Fact]
    public void Each_interpreter_is_known_by_its_digest_volume_file_id_and_size()
    {
        IReadOnlyList<InterpreterIdentity> interpreters = Interpreters.Resolve();

        Assert.Equal(["powershell", "cmd"], interpreters.Take(2).Select(static interpreter => interpreter.Shell), StringComparer.Ordinal);
        Assert.All(interpreters, static interpreter =>
        {
            byte[] bytes = File.ReadAllBytes(interpreter.Path);
            Assert.Equal(new Sha256Digest(SHA256.HashData(bytes)), interpreter.Sha256);
            Assert.Equal(bytes.LongLength, interpreter.Size);
            Assert.NotEqual(0UL, interpreter.VolumeSerial);
            Assert.True(UInt128.TryParse(interpreter.FileId, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out UInt128 id) && interpreter.FileId.Length == 32 && id != 0);
        });
        Assert.All(interpreters.Take(2), static interpreter => Assert.StartsWith(Environment.SystemDirectory, interpreter.Path, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(
            File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe")),
            interpreters.Any(static interpreter => string.Equals(interpreter.Shell, "pwsh", StringComparison.Ordinal)));
    }

    [Fact]
    public void PowerShell_7_is_offered_only_from_its_place_in_Program_Files()
    {
        string programFiles = Directory.CreateTempSubdirectory("ag1-programfiles-").FullName;
        try
        {
            IReadOnlyList<InterpreterIdentity> without = Interpreters.Resolve(Environment.SystemDirectory, programFiles);
            string pwsh = Path.Combine(programFiles, "PowerShell", "7", "pwsh.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(pwsh)!);
            File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), pwsh);

            IReadOnlyList<InterpreterIdentity> with = Interpreters.Resolve(Environment.SystemDirectory, programFiles);

            Assert.Equal(["powershell", "cmd"], without.Select(static interpreter => interpreter.Shell), StringComparer.Ordinal);
            Assert.Equal(["powershell", "cmd", "pwsh"], with.Select(static interpreter => interpreter.Shell), StringComparer.Ordinal);
            Assert.Equal(pwsh, with[2].Path, ignoreCase: true);
            Assert.Equal(new Sha256Digest(SHA256.HashData(File.ReadAllBytes(pwsh))), with[2].Sha256);
        }
        finally
        {
            Directory.Delete(programFiles, recursive: true);
        }
    }
}
