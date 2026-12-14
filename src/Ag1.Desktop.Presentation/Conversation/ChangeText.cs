using System.Globalization;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>The words of a change card (C26).</summary>
public static class ChangeText
{
    /// <summary>Lines added and removed, with a true minus sign.</summary>
    public static string Lines(int added, int removed) => string.Create(CultureInfo.CurrentCulture, $"+{added} −{removed}");

    /// <summary>
    /// The card's one line: "Changed 3 files · +42 −7" (the lines only when every file's are known), or, with no file, "Ran 1
    /// command in the workspace"; empty when there is no card.
    /// </summary>
    public static string Summary(IReadOnlyList<ChangeRow> changes, int more, int commands)
    {
        ArgumentNullException.ThrowIfNull(changes);
        int files = changes.Count + more;
        if (files == 0)
        {
            return commands == 0 ? string.Empty : string.Create(CultureInfo.CurrentCulture, $"Ran {commands} {(commands == 1 ? "command" : "commands")} in the workspace");
        }

        string line = string.Create(CultureInfo.CurrentCulture, $"Changed {files} {(files == 1 ? "file" : "files")}");
        return more == 0 && changes.All(static change => change.Added is not null && change.Removed is not null)
            ? line + " · " + Lines(changes.Sum(static change => change.Added!.Value), changes.Sum(static change => change.Removed!.Value))
            : line;
    }

    /// <summary>What the card says of commands whose changes are not tracked; empty when none ran.</summary>
    public static string CommandsNote(int files, int commands) => (files, commands) switch
    {
        (_, 0) => string.Empty,
        (0, _) => "What a command changes is not tracked, so no file is listed.",
        (_, 1) => "1 command also ran in the workspace; what it changed is not listed here.",
        _ => string.Create(CultureInfo.CurrentCulture, $"{commands} commands also ran in the workspace; what they changed is not listed here."),
    };

    /// <summary>What the card says of files beyond those listed; empty when every one is.</summary>
    public static string MoreNote(int more) => more switch
    {
        0 => string.Empty,
        1 => "And 1 more file.",
        _ => string.Create(CultureInfo.CurrentCulture, $"And {more} more files."),
    };
}
