using System.Buffers;
using System.Text.Json;
using Ag1.Domain.Containment;

namespace Ag1.Tools.Catalog;

/// <summary>
/// Path arguments in the forms models write that the textual rules refuse (plan revision 76,
/// design notes C20; audit T8): a leading <c>ws:/</c> or <c>ws:</c>, a leading <c>./</c> or
/// <c>.\</c> and one trailing separator are taken off; when the workspace root is known, an absolute path that lies
/// below it (<c>C:\work\app\src\a.cs</c>, <c>C:/work/app/src</c>, <c>\\?\C:\work\app\x</c> or <c>/c/work/app/x</c>)
/// becomes the path below it; and for an optional path the root itself (<c>""</c>, <c>.</c>, <c>./</c>, <c>/</c>, or the
/// root's absolute path) means the workspace root. This is text only, before the arguments are made canonical and
/// digested: only a path that <see cref="WorkspacePath.TryParse"/> refuses is ever rewritten, and the rewritten path is
/// used only when it accepts it, so a call accepted before keeps its arguments, its digest and its idempotency key, every
/// path is still a relative one the tool host resolves below its root handle, and nothing outside the root can be named.
/// </summary>
public static class ForgivenPaths
{
    private const string WorkspacePrefix = "ws:";
    private const string ExtendedPrefix = @"\\?\";

    /// <summary>
    /// What <paramref name="path"/> becomes: itself when it is accepted or cannot be forgiven; another path; or, for an
    /// <paramref name="optional"/> path, null for the workspace root. Without <paramref name="workspaceRoot"/> no
    /// absolute path is forgiven.
    /// </summary>
    public static string? Forgive(string path, bool optional, string? workspaceRoot = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (WorkspacePath.TryParse(path, out _, out _))
        {
            return path;
        }

        string forgiven = path;
        if (forgiven.StartsWith(WorkspacePrefix, StringComparison.OrdinalIgnoreCase))
        {
            // The workspace's own notation, ws:/src or ws:src; what follows must stand on its own.
            forgiven = forgiven[WorkspacePrefix.Length..];
            if (forgiven.Length > 0 && IsSeparator(forgiven[0]))
            {
                forgiven = forgiven[1..];
            }
        }
        else if (workspaceRoot is not null && Below(forgiven, workspaceRoot) is { } inside)
        {
            if (inside.Length == 0)
            {
                return optional ? null : path;
            }

            forgiven = inside;
        }

        if (forgiven.Length >= 2 && IsSeparator(forgiven[^1]) && !IsSeparator(forgiven[^2]))
        {
            forgiven = forgiven[..^1];
        }

        // The root itself: for an optional path the workspace root, for a required one nothing to forgive.
        if (forgiven is "" or "." or "./" or ".\\" or "/" or "\\")
        {
            return optional ? null : path;
        }

        // A leading ./ or .\ names the folder the path starts in; a separator after it, or a .. later, stays refused.
        while (forgiven.Length > 2 && forgiven[0] == '.' && IsSeparator(forgiven[1]) && !IsSeparator(forgiven[2]))
        {
            forgiven = forgiven[2..];
        }

        return WorkspacePath.TryParse(forgiven, out _, out _) ? forgiven : path;
    }

    /// <summary>
    /// The arguments with <paramref name="name"/> forgiven, as a new document; null when they need no rewriting. Arguments
    /// that are not an object, or whose value is not a string, are left for the schema to refuse.
    /// </summary>
    public static JsonDocument? Apply(JsonElement arguments, string name, bool optional, string? workspaceRoot = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string path = value.GetString()!;
        string? forgiven = Forgive(path, optional, workspaceRoot);
        if (string.Equals(forgiven, path, StringComparison.Ordinal))
        {
            return null;
        }

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (JsonProperty member in arguments.EnumerateObject())
            {
                if (!string.Equals(member.Name, name, StringComparison.Ordinal))
                {
                    member.WriteTo(writer);
                }
                else if (forgiven is not null)
                {
                    writer.WriteString(name, forgiven);
                }
            }

            writer.WriteEndObject();
        }

        return JsonDocument.Parse(buffer.WrittenMemory);
    }

    /// <summary>What a refused path is, in words, and what to give instead.</summary>
    public static string Explain(string name, PathRefusal refusal)
    {
        string what = refusal switch
        {
            PathRefusal.Empty => "it is empty",
            PathRefusal.UncOrDevice => "it names a network share or a device",
            PathRefusal.Rooted => "it starts at a drive or at the root of one, and is not a path inside the workspace",
            PathRefusal.EmptyComponent => "it has an empty part, as in a//b",
            PathRefusal.DotComponent => "it has a . or .. part; paths never step out of a folder",
            PathRefusal.AlternateDataStream => "it has a colon",
            PathRefusal.ForbiddenCharacter => "it has one of * ? \" < > |",
            PathRefusal.ControlCharacter => "it has a control character",
            PathRefusal.TrailingDotOrSpace => "a part of it ends with a dot or a space",
            PathRefusal.DeviceName => "a part of it is a device name such as CON or NUL",
            PathRefusal.ComponentTooLong => "a part of it is longer than 255 characters",
            PathRefusal.TooLong => "it is longer than a path may be",
            PathRefusal.TooDeep => "it has more than 64 parts",
            _ => "it is not a workspace path",
        };

        return $"$/{name}: the path is refused because {what}. Give a path relative to the workspace root, with / between folders, for example src/app.cs";
    }

    /// <summary>
    /// The part of the absolute <paramref name="path"/> below <paramref name="workspaceRoot"/>, with <c>/</c> between its
    /// components; empty for the root itself; null when the path is not absolute or does not start with the root. Case is
    /// ignored, as Windows ignores it. What is returned is text the caller still judges with <see cref="WorkspacePath.TryParse"/>.
    /// </summary>
    private static string? Below(string path, string workspaceRoot)
    {
        string root = workspaceRoot.Replace('/', '\\').TrimEnd('\\');
        string text = path;
        if (text.StartsWith(ExtendedPrefix, StringComparison.Ordinal) && IsDrive(text.AsSpan(ExtendedPrefix.Length)))
        {
            text = text[ExtendedPrefix.Length..];
        }
        else if (text.Length >= 2 && text[0] == '/' && char.IsAsciiLetter(text[1]) && (text.Length == 2 || text[2] == '/'))
        {
            // The form of Git's shell and MSYS: /c/work/app is C:\work\app.
            text = text[1] + ":" + (text.Length == 2 ? string.Empty : text[2..]);
        }

        text = text.Replace('/', '\\');
        if (root.Length < 2 || !IsDrive(root) || !IsDrive(text) || !text.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string rest = text[root.Length..];
        if (rest.Length == 0 || rest is "\\")
        {
            return string.Empty;
        }

        // A separator must follow the root, so C:\work\app2 is not below C:\work\app; exactly one, so the rest is relative.
        return rest[0] == '\\' && rest.Length > 1 && rest[1] != '\\' ? rest[1..].Replace('\\', '/') : null;
    }

    private static bool IsDrive(ReadOnlySpan<char> text) => text.Length >= 2 && char.IsAsciiLetter(text[0]) && text[1] == ':';

    private static bool IsSeparator(char c) => c is '/' or '\\';
}
