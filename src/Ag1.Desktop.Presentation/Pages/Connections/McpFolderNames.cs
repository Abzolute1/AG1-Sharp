using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>Keep short names for unique folders and disambiguate equal leaf names with full paths.</summary>
internal static class McpFolderNames
{
    public static IReadOnlyList<string> Of(IReadOnlyList<WorkspaceInfoBody> folders)
    {
        string[] names = [.. folders.Select(static folder => Path.GetFileName(folder.RootPath.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : folder.RootPath)];
        HashSet<string> duplicates = names.GroupBy(static name => name, StringComparer.OrdinalIgnoreCase)
            .Where(static group => group.Count() > 1).Select(static group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. names.Select((name, index) => duplicates.Contains(name) ? folders[index].RootPath : name)];
    }
}
