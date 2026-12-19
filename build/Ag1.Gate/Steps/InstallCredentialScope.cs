using System.Security.Cryptography;
using System.Text;

namespace Ag1.Gate.Steps;

/// <summary>Only the two targets the isolated install test writes, scoped like WindowsVault.PrefixOf.</summary>
internal sealed class InstallCredentialScope
{
    private readonly string _prefix;

    public InstallCredentialScope(string dataRoot)
    {
        string install = Path.GetFullPath(dataRoot).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
        _prefix = $"AG1Sharp/{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(install)).AsSpan(0, 4))}/";
    }

    public bool Contains(string name) => name.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase);

    public bool IsTestTarget(string name) => Contains(name) && name[_prefix.Length..] is "provider/install-test" or "install/fingerprint-key";
}
