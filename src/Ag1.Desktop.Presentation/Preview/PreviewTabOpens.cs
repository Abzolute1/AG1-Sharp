using System.Text;
using System.Text.Json;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Domain.Containment;
using Ag1.Domain.Preview;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// What a chat's own record says it showed in the preview (2026-12-13, the owner: "in my preview panel I don't have any banners to switch
/// between older generated preview files"): each <c>preview</c> call of the conversation that opened something and succeeded, and each
/// <c>mockup</c> call that did, as the pane's tabs name them. Nothing is kept for this: the turns the Host reads are the record.
/// </summary>
public static class PreviewTabOpens
{
    /// <summary>The key of the chat's own board of mockups: the <c>open</c> target that shows it.</summary>
    public const string MockupsKey = PreviewActions.MockupsTarget;

    /// <summary>The longest title a tab keeps, in characters; the strip trims it further to its width.</summary>
    public const int LongestTitle = 120;

    /// <summary>
    /// The pages <paramref name="turns"/> opened, oldest first, each once with the sequence number of the turn of its latest open (its
    /// stamp): the key of each, a file's path in the folder as the Host names it, a folder's board with its slash, or
    /// <see cref="MockupsKey"/>; and how many mockups by name the chat's <c>mockup</c> calls showed.
    /// </summary>
    public static (IReadOnlyList<(string Key, long Stamp)> Opens, int Mockups) Of(IEnumerable<TurnItem> turns)
    {
        ArgumentNullException.ThrowIfNull(turns);
        var order = new List<string>();
        var stamps = new Dictionary<string, long>(StringComparer.Ordinal);
        var mockups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (TurnItem turn in turns.OrderBy(static turn => turn.Seq))
        {
            foreach (ToolCallItem call in turn.Answers.SelectMany(static answer => answer.Calls ?? []))
            {
                if (!string.Equals(call.Outcome, "done", StringComparison.Ordinal) || KeyOf(call) is not { } key)
                {
                    continue;
                }

                if (!stamps.ContainsKey(key))
                {
                    order.Add(key);
                }

                stamps[key] = turn.Seq;
                if (string.Equals(call.Tool, "mockup", StringComparison.Ordinal) && Text(call.Arguments, "name") is { Length: > 0 } name)
                {
                    _ = mockups.Add(name);
                }
            }
        }

        return ([.. order.Select(key => (key, stamps[key]))], mockups.Count);
    }

    private static string? Text(string arguments, string name)
    {
        try
        {
            using JsonDocument read = JsonDocument.Parse(arguments);
            return read.RootElement.ValueKind == JsonValueKind.Object && read.RootElement.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The key of what one call showed: a <c>mockup</c> call shows the chat's board of mockups; a <c>preview</c> call's <c>open</c> a file,
    /// a folder's board or that board; null for any other call, and for a target that names no file of the folder.
    /// </summary>
    public static string? KeyOf(ToolCallItem call)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (string.Equals(call.Tool, "mockup", StringComparison.Ordinal))
        {
            return MockupsKey;
        }

        return string.Equals(call.Tool, "preview", StringComparison.Ordinal) && call.Arguments.Length > 0
            && string.Equals(Text(call.Arguments, "action"), PreviewActions.Open, StringComparison.Ordinal)
            ? KeyOf(Text(call.Arguments, "target"))
            : null;
    }

    /// <summary>The key of an <c>open</c> target, as the Host reads it: null for an address, or a path that is no file of the folder.</summary>
    public static string? KeyOf(string? target)
    {
        if (string.Equals(target, MockupsKey, StringComparison.Ordinal))
        {
            return MockupsKey;
        }

        if (PreviewTargets.IsLoopbackAddress(target, out _) || PreviewTargets.FileOf(target) is not { } file)
        {
            return null;
        }

        return string.Join('/', file.Components) + (PreviewTargets.IsFolder(target) ? "/" : string.Empty);
    }

    /// <summary>The key of what the pane shows: a mockup opened at full size from a board is that board's.</summary>
    public static string? KeyOf(PreviewPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        PreviewBoard? board = page.Board ?? page.ReturnTo;
        return board is { IsMockups: true } ? MockupsKey
            : board is not null ? board.Folder + "/"
            : page.Name.Length > 0 ? KeyOf(page.Name) ?? page.Name
            : null;
    }

    /// <summary>The path of a file's key, as the Host serves it from the folder's root; null for a board.</summary>
    public static WorkspacePath? FileOf(string key) => key.EndsWith('/') || string.Equals(key, MockupsKey, StringComparison.Ordinal) ? null : PreviewTargets.FileOf(key);

    /// <summary>
    /// A page's title as a tab shows it: plain text on one line, whatever it holds. Control and format characters, line and paragraph
    /// separators become spaces, runs of space become one, and a title longer than <see cref="LongestTitle"/> ends in an ellipsis. Markup is
    /// text like any other: the strip draws characters, never parses them.
    /// </summary>
    public static string Plain(string? title)
    {
        if (string.IsNullOrEmpty(title))
        {
            return string.Empty;
        }

        var line = new StringBuilder(Math.Min(title.Length, LongestTitle + 1));
        bool space = false;
        foreach (char letter in title)
        {
            if (char.IsWhiteSpace(letter) || char.IsControl(letter) || char.GetUnicodeCategory(letter) is System.Globalization.UnicodeCategory.Format
                or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator)
            {
                space = line.Length > 0;
                continue;
            }

            if (space)
            {
                line.Append(' ');
                space = false;
            }

            line.Append(letter);
            if (line.Length > LongestTitle)
            {
                break;
            }
        }

        string plain = line.ToString();
        return plain.Length <= LongestTitle ? plain : plain[..(LongestTitle - 1)].TrimEnd() + "…";
    }

    /// <summary>What a tab is called before its page said its title: its file's name, or a board's folder with its slash.</summary>
    public static string NameOf(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (string.Equals(key, MockupsKey, StringComparison.Ordinal))
        {
            return "Mockups";
        }

        if (key.EndsWith('/'))
        {
            return key;
        }

        int slash = key.LastIndexOf('/');
        return slash < 0 ? key : key[(slash + 1)..];
    }
}
