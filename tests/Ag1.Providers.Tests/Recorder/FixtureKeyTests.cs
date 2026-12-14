using Ag1.Domain.Secrets;
using Ag1.Testing;

namespace Ag1.Providers.Tests.Recorder;

/// <summary>
/// P5.4 contract 11: no fixture holds a string matching a known key shape (plan revision 66,
/// design notes C4). Every file under <c>fixtures/</c> is read line by line and asked of a
/// redactor that was told no value, so only the shapes count: <c>sk-ant-</c> and <c>sk-</c> keys, bearer tokens and
/// <c>x-api-key</c> lines.
/// </summary>
public sealed class FixtureKeyTests
{
    [Fact]
    public void No_line_of_any_fixture_holds_a_key_shape()
    {
        var redactor = new Redactor();
        string root = RepositoryPaths.Fixture();
        string[] files = Directory.GetFiles(root, "*", SearchOption.AllDirectories);

        var found = new List<string>();
        foreach (string file in files)
        {
            int number = 0;
            foreach (string line in File.ReadLines(file))
            {
                number++;
                if (!string.Equals(redactor.Redact(line), line, StringComparison.Ordinal))
                {
                    found.Add($"{Path.GetRelativePath(root, file)}:{number}");
                }
            }
        }

        Assert.True(files.Length > 500, $"only {files.Length} fixture files were found under {root}");
        Assert.Empty(found);
    }

    [Theory]
    [InlineData("data: {\"key\":\"sk-ant-api03-abcdefghij\"}")]
    [InlineData("the key sk-proj-abcdefghijklmnop leaked")]
    [InlineData("Authorization: Bearer abcdefgh.ijkl")]
    [InlineData("x-api-key: anything")]
    public void The_scan_finds_each_shape_on_a_line(string line) =>
        Assert.NotEqual(line, new Redactor().Redact(line), StringComparer.Ordinal);
}
