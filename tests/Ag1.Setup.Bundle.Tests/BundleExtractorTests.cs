using System.IO.Compression;
using System.Text;

namespace Ag1.Setup.Bundle.Tests;

/// <summary>
/// The unpacking of the carried release: a whole release lands as it was zipped; an entry that would leave the folder, or that names a
/// rooted path, stops it; and after any failure nothing that was unpacked is left behind.
/// </summary>
public sealed class BundleExtractorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ag1-bundle-tests-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void A_release_is_unpacked_file_for_file_with_its_folders()
    {
        using MemoryStream zip = Zip(("ag1s-setup.exe", "setup"), ("manifest.json", "{}"), ("Guide/user-guide.md", "guide"), ("contained/tools/a.txt", "a"), ("empty/", null));
        string target = Path.Combine(_root, "out");

        int files = BundleExtractor.ExtractToNew(zip, target);

        Assert.Equal(4, files);
        Assert.Equal("setup", File.ReadAllText(Path.Combine(target, "ag1s-setup.exe")));
        Assert.Equal("guide", File.ReadAllText(Path.Combine(target, "Guide", "user-guide.md")));
        Assert.Equal("a", File.ReadAllText(Path.Combine(target, "contained", "tools", "a.txt")));
        Assert.True(Directory.Exists(Path.Combine(target, "empty")));
        Assert.Equal(4, Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories).Count());
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("good/../../evil.txt")]
    [InlineData("..\\evil.txt")]
    [InlineData("good/..\\..\\evil.txt")]
    public void An_entry_that_would_leave_the_folder_is_refused_and_nothing_is_left(string name)
    {
        using MemoryStream zip = Zip(("first.txt", "1"), ("sub/second.txt", "2"), (name, "evil"));
        string target = Path.Combine(_root, "out");

        InvalidDataException refused = Assert.Throws<InvalidDataException>(() => BundleExtractor.ExtractToNew(zip, target));

        Assert.Contains("outside the folder", refused.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(target));
        Assert.False(File.Exists(Path.Combine(_root, "evil.txt")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    [Theory]
    [InlineData("C:/evil.txt")]
    [InlineData("C:evil.txt")]
    [InlineData("/evil.txt")]
    [InlineData("\\evil.txt")]
    [InlineData("\\\\server\\share\\evil.txt")]
    [InlineData("//server/share/evil.txt")]
    [InlineData("file.txt:stream")]
    public void A_rooted_or_absolute_name_is_refused_and_nothing_is_left(string name)
    {
        using MemoryStream zip = Zip(("first.txt", "1"), (name, "evil"));
        string target = Path.Combine(_root, "out");

        InvalidDataException refused = Assert.Throws<InvalidDataException>(() => BundleExtractor.ExtractToNew(zip, target));

        Assert.Contains("absolute or rooted", refused.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(target));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    [Fact]
    public void A_name_given_twice_fails_and_an_existing_empty_folder_is_left_empty()
    {
        using MemoryStream zip = Zip(("a.txt", "1"), ("A.txt", "2"));
        string target = Directory.CreateDirectory(Path.Combine(_root, "out")).FullName;

        _ = Assert.Throws<InvalidDataException>(() => BundleExtractor.ExtractToNew(zip, target));

        Assert.True(Directory.Exists(target));
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
    }

    [Fact]
    public void A_failure_while_writing_deletes_what_was_already_unpacked()
    {
        // Both names pass the checks, but the second needs a folder where the first already wrote a file: the write fails part way.
        using MemoryStream zip = Zip(("a.txt", "1"), ("b/c.txt", "2"), ("a.txt/d.txt", "3"));
        string target = Path.Combine(_root, "out");

        _ = Assert.Throws<IOException>(() => BundleExtractor.ExtractToNew(zip, target));

        Assert.False(Directory.Exists(target));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    [Fact]
    public void A_damaged_zip_fails_and_leaves_nothing()
    {
        using var zip = new MemoryStream(Encoding.ASCII.GetBytes("this is not a zip"));
        string target = Path.Combine(_root, "out");

        _ = Assert.Throws<InvalidDataException>(() => BundleExtractor.ExtractToNew(zip, target));

        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public void A_zip_without_files_is_refused()
    {
        using MemoryStream zip = Zip(("only-a-folder/", null));
        string target = Path.Combine(_root, "out");

        _ = Assert.Throws<InvalidDataException>(() => BundleExtractor.ExtractToNew(zip, target));

        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public void A_folder_that_is_not_empty_is_not_unpacked_into_and_is_not_touched()
    {
        using MemoryStream zip = Zip(("a.txt", "1"));
        string target = Directory.CreateDirectory(Path.Combine(_root, "out")).FullName;
        File.WriteAllText(Path.Combine(target, "mine.txt"), "mine");

        _ = Assert.Throws<IOException>(() => BundleExtractor.ExtractToNew(zip, target));

        Assert.Equal(["mine.txt"], Directory.EnumerateFileSystemEntries(target).Select(Path.GetFileName), StringComparer.Ordinal);
    }

    [Fact]
    public void Remove_deletes_a_tree_and_answers_true_for_a_folder_that_is_gone()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "tree", "deep")).Parent!.FullName;
        File.WriteAllText(Path.Combine(folder, "deep", "f.txt"), "x");

        Assert.True(BundleExtractor.Remove(folder));
        Assert.False(Directory.Exists(folder));
        Assert.True(BundleExtractor.Remove(folder));
    }

    /// <summary>A zip in memory; a null content makes a folder entry.</summary>
    private static MemoryStream Zip(params (string Name, string? Content)[] entries)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string? content) in entries)
            {
                ZipArchiveEntry entry = archive.CreateEntry(name);
                if (content is not null)
                {
                    using Stream output = entry.Open();
                    output.Write(Encoding.UTF8.GetBytes(content));
                }
            }
        }

        stream.Position = 0;
        return stream;
    }
}
