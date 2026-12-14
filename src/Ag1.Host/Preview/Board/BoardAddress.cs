using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Host.Preview.Board;

/// <summary>
/// The harness's own addresses on a session's file server (design spec P9.0b, plan revision 177): everything under <c>/.ag1s/</c>.
/// No file of the folder is ever served there, since the server never serves <c>.ag1s</c> from the folder, so no workspace file can take
/// the board's place, however the address is written: the path is percent-decoded and judged by the same rules as a file's before its
/// first component is compared, so <c>/%2Eag1s/</c> and <c>/.AG1S/</c> are reserved too, and <c>..</c> is refused as everywhere.
/// </summary>
/// <param name="Route">What is asked for.</param>
/// <param name="Folder">For a page or a list: the folder, its components joined by <c>/</c>.</param>
/// <param name="After">For a list: the version the board has seen, after which it waits for the next.</param>
internal sealed record BoardAddress(BoardRoute Route, string? Folder = null, long? After = null)
{
    /// <summary>For a session's board, its list or one of its mockups (2026-12-10): the session.</summary>
    public Domain.Ids.SessionId? Session { get; init; }

    /// <summary>For one mockup of a session's board: its name.</summary>
    public string? Mockup { get; init; }

    /// <summary>For one mockup of a session's board: the version asked for; null for its latest.</summary>
    public int? Version { get; init; }

    /// <summary>The first component of every reserved address.</summary>
    public const string Prefix = ".ag1s";

    private static readonly BoardAddress Nothing = new(BoardRoute.None);

    /// <summary>
    /// The reserved address <paramref name="target"/> names; <see cref="BoardRoute.None"/> for one under <c>/.ag1s/</c> that names
    /// nothing; null when the target is not under <c>/.ag1s/</c>, and so is a file's address.
    /// </summary>
    public static BoardAddress? Of(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!target.StartsWith('/') || target.StartsWith("//", StringComparison.Ordinal))
        {
            return null;
        }

        int end = target.IndexOfAny(['?', '#']);
        string raw = end < 0 ? target : target[..end];
        string? path = FilePaths.Decode(raw[1..]);
        if (path is null)
        {
            return null;
        }

        string[] parts = path.Split('/');
        if (!parts[0].Equals(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // Under the reserved prefix: whatever is not exactly one of the board's addresses is nothing, never a file.
        if (path.Contains('\\', StringComparison.Ordinal) || path.Any(char.IsControl))
        {
            return Nothing;
        }

        string query = end >= 0 && target[end] == '?' ? target[(end + 1)..].Split('#')[0] : string.Empty;
        return parts switch
        {
            [_, "board.js"] => new BoardAddress(BoardRoute.Script),
            [_, "board.css"] => new BoardAddress(BoardRoute.Style),
            [_, "board.svg"] => new BoardAddress(BoardRoute.Icon),
            [_, "board", .. var folder, ""] when FolderOf(folder) is { } named => new BoardAddress(BoardRoute.Page, named),
            [_, "list", .. var folder, ""] when FolderOf(folder) is { } named && AfterOf(query, out long? after) => new BoardAddress(BoardRoute.List, named, after),
            [_, "text", .. var file] when file.Length > 0 && FilePaths.Resolve("/" + string.Join('/', file.Select(Uri.EscapeDataString))) is { } named => new BoardAddress(BoardRoute.Text, named),
            [_, MockupsPart, var session, ""] when SessionOf(session) is { } id && query.Length == 0 => new BoardAddress(BoardRoute.MockupPage) { Session = id },
            [_, MockupsPart, var session, "list"] when SessionOf(session) is { } id && AfterOf(query, out long? after) => new BoardAddress(BoardRoute.MockupList, After: after) { Session = id },
            [_, MockupsPart, var session, var file] when SessionOf(session) is { } id && BoardLayouts.MockupNameOf(file) is { } name && VersionOf(query, out int? version)
                => new BoardAddress(BoardRoute.MockupDocument) { Session = id, Mockup = name, Version = version },
            _ => Nothing,
        };
    }

    /// <summary>The address of <paramref name="session"/>'s board of mockups (2026-12-10): <c>/.ag1s/mockups/SESSION/</c>.</summary>
    public static string MockupsOf(Domain.Ids.SessionId session) => "/" + Prefix + "/" + MockupsPart + "/" + session + "/";

    private const string MockupsPart = "mockups";

    /// <summary>A session's id exactly as it is written, never another spelling of it.</summary>
    private static Domain.Ids.SessionId? SessionOf(string text) =>
        Domain.Ids.SessionId.TryParse(text, out Domain.Ids.SessionId id) && string.Equals(id.ToString(), text, StringComparison.Ordinal) ? id : null;

    /// <summary>The <c>v</c> of the query: nothing, or <c>v=</c> and a version from 1; anything else is refused.</summary>
    private static bool VersionOf(string query, out int? version)
    {
        version = null;
        if (query.Length == 0)
        {
            return true;
        }

        if (!query.StartsWith("v=", StringComparison.Ordinal) || !int.TryParse(query.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number < 1)
        {
            return false;
        }

        version = number;
        return true;
    }

    /// <summary>The address of <paramref name="path"/> shown as text (row D-P8-118): <c>/.ag1s/text/PATH</c>.</summary>
    public static string TextOf(string path) => "/" + Prefix + "/text/" + Escaped(path);

    /// <summary>The address of <paramref name="folder"/>'s board, from the server's root: <c>/.ag1s/board/FOLDER/</c>.</summary>
    public static string PageOf(string folder) => "/" + Prefix + "/board/" + Escaped(folder) + "/";

    /// <summary>The address of <paramref name="folder"/>'s list.</summary>
    public static string ListOf(string folder) => "/" + Prefix + "/list/" + Escaped(folder) + "/";

    private static string Escaped(string folder) => string.Join('/', folder.Split('/').Select(Uri.EscapeDataString));

    private static string? FolderOf(string[] components) => components.Length == 0 ? null : BoardLayouts.FolderOf(string.Join('/', components)) is { } folder && folder.Split('/').Length == components.Length ? folder : null;

    /// <summary>The <c>after</c> of the query: nothing, or <c>after=</c> and a number; anything else is refused.</summary>
    private static bool AfterOf(string query, out long? after)
    {
        after = null;
        if (query.Length == 0)
        {
            return true;
        }

        if (!query.StartsWith("after=", StringComparison.Ordinal) || !long.TryParse(query.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out long version))
        {
            return false;
        }

        after = version;
        return true;
    }
}
