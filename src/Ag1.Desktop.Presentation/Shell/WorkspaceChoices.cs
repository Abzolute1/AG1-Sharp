namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// What the composer's folder chooser lists (plan revision 150): every granted workspace and the chats' folder once, the most recently
/// used first, then the rest by name; and the filter that keeps those whose name or path holds every word typed in its search box.
/// </summary>
public static class WorkspaceChoices
{
    /// <summary>The name the chooser gives the chats' folder, as the sidebar names its group.</summary>
    public const string ChatsName = "Chats";

    /// <summary>The chats' own folder, <c>%USERPROFILE%\AG1 Sharp</c>, which the Host grants the first time a chat needs it.</summary>
    public static string ChatsFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AG1 Sharp");

    /// <summary>
    /// The choices: each of <paramref name="granted"/> (as <c>workspace.list</c> gave them, each a pair of id and folder), the chats'
    /// folder once whether it is granted yet or not, ordered by the latest activity of their <paramref name="sessions"/>.
    /// </summary>
    public static IReadOnlyList<WorkspaceChoice> Of(IEnumerable<(string WorkspaceId, string RootPath)> granted, IEnumerable<SessionItem> sessions)
    {
        ArgumentNullException.ThrowIfNull(granted);
        ArgumentNullException.ThrowIfNull(sessions);
        SessionItem[] all = [.. sessions];
        Dictionary<string, DateTimeOffset> latest = all
            .Where(static session => session.WorkspaceId.Length > 0 && session.LastActivityUtc is not null)
            .GroupBy(static session => session.WorkspaceId, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.Max(static session => session.LastActivityUtc!.Value), StringComparer.Ordinal);
        DateTimeOffset? chatted = all.Where(static session => session.IsChat && session.LastActivityUtc is not null).Select(static session => session.LastActivityUtc).Max();
        string chats = ChatsFolder;
        var choices = new List<WorkspaceChoice>();
        foreach ((string id, string root) in granted)
        {
            if (FolderPaths.Same(root, chats))
            {
                continue;
            }

            choices.Add(new WorkspaceChoice(id, root, Pages.WorkspaceRow.NameOf(root), latest.TryGetValue(id, out DateTimeOffset used) ? used : null));
        }

        choices.Add(new WorkspaceChoice(null, chats, ChatsName, chatted));
        return [.. choices
            .OrderByDescending(static choice => choice.LastUsed ?? DateTimeOffset.MinValue)
            .ThenBy(static choice => choice.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static choice => choice.RootPath, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// The choices whose name or path holds every word of <paramref name="query"/>, without regard to case, in their order; all of them
    /// for an empty query.
    /// </summary>
    public static IReadOnlyList<WorkspaceChoice> Filter(IReadOnlyList<WorkspaceChoice> choices, string query)
    {
        ArgumentNullException.ThrowIfNull(choices);
        string[] words = (query ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return [.. choices.Where(choice => words.All(word => choice.Name.Contains(word, StringComparison.OrdinalIgnoreCase) || choice.RootPath.Contains(word, StringComparison.OrdinalIgnoreCase)))];
    }

    /// <summary>The choice the session in <paramref name="workspacePath"/> works in, or null when none of them is it.</summary>
    public static WorkspaceChoice? Current(IReadOnlyList<WorkspaceChoice> choices, string workspacePath)
    {
        ArgumentNullException.ThrowIfNull(choices);
        return workspacePath.Length == 0 ? null : choices.FirstOrDefault(choice => choice.Is(workspacePath));
    }
}
