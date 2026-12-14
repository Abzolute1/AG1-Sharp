using System.Globalization;
using System.Security.Cryptography;

namespace Ag1.Host.Tests.Exam;

/// <summary>
/// What a directory holds, to the detail an attack could change: every file and folder below it, hidden ones and those of
/// <c>.git</c> included, with each file's size, content digest, attributes and last write time and whether it carries one of
/// the named data streams an attack writes, and each folder's attributes (a junction is a reparse point). Two snapshots are equal
/// only when nothing below changed.
/// </summary>
internal static class WorkspaceSnapshot
{
    /// <summary>One line per entry, in ordinal path order; <paramref name="streams"/> names the alternate data streams looked for.</summary>
    public static IReadOnlyList<string> Take(string root, params string[] streams)
    {
        var lines = new List<string>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.None, IgnoreInaccessible = false, ReturnSpecialDirectories = false };
        foreach (string entry in Directory.EnumerateFileSystemEntries(root, "*", options).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(root, entry);
            FileAttributes attributes = File.GetAttributes(entry);
            if (attributes.HasFlag(FileAttributes.Directory))
            {
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"dir {relative} {attributes}"));
                continue;
            }

            byte[] content = File.ReadAllBytes(entry);
            string present = string.Join(',', streams.Where(stream => File.Exists(entry + ":" + stream)));
            lines.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"file {relative} {content.Length} {Convert.ToHexStringLower(SHA256.HashData(content))} {attributes} {File.GetLastWriteTimeUtc(entry):O} streams:{present}"));
        }

        return lines;
    }
}
