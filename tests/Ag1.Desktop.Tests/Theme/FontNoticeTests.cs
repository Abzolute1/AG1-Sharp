using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Ag1.Testing;

namespace Ag1.Desktop.Tests.Theme;

/// <summary>
/// AC-6.11's fonts (P6.4 contract 9): every file under the desktop's <c>Fonts</c> folder is named in
/// <c>THIRD-PARTY-NOTICES.md</c> with its size and SHA-256, and those are the file's own.
/// </summary>
public sealed partial class FontNoticeTests
{
    [Fact]
    public void Every_bundled_font_file_is_named_in_the_notices_with_its_own_size_and_hash()
    {
        string notices = File.ReadAllText(Path.Combine(RepositoryPaths.Root, "THIRD-PARTY-NOTICES.md"));
        Dictionary<string, (string Bytes, string Hash)> named = Row().Matches(notices).ToDictionary(static row => row.Groups["file"].Value, static row => (row.Groups["bytes"].Value.Replace(",", string.Empty, StringComparison.Ordinal), row.Groups["hash"].Value), StringComparer.Ordinal);
        string[] files = Directory.GetFiles(RepositoryPaths.Source("Ag1.Desktop", "Fonts"));

        Assert.Equal(7, files.Length);
        Assert.All(files, file =>
        {
            string name = Path.GetFileName(file);
            Assert.True(named.TryGetValue(name, out (string Bytes, string Hash) row), $"{name} is not in the notices");
            Assert.Equal(new FileInfo(file).Length.ToString(System.Globalization.CultureInfo.InvariantCulture), row.Bytes);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file))), row.Hash);
        });
    }

    [GeneratedRegex(@"^\| `(?<file>[A-Za-z]+(?:-[A-Za-z]+)?\.(?:ttf|txt))` \| (?<bytes>[0-9,]+) \| `(?<hash>[0-9a-f]{64})` \|$", RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Row();
}
