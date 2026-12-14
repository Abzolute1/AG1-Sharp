using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// <c>source_context</c> (P4.4 contract 7; plan revision 38, S5): a capsule of at most 8 excerpts. Each file is opened
/// through the workspace handle (PA-2 to PA-6), as <c>read</c> opens one, read whole and hashed; a hostile path fails
/// the call as it fails <c>read</c>. The excerpts fill the capsule's size in order; one that does not fit is cut at a
/// line, and those after it get no text (R8).
/// </summary>
internal sealed class SourceContextTool : ITool
{
    public const int MaxExcerpts = 8;
    public const int DefaultChars = 12_000, MinChars = 4_000, MaxChars = 24_000;
    public const long MaxFileBytes = 8L * 1024 * 1024;

    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public string Name => ToolNames.SourceContext;

    public async ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        SourceContextArguments call = ToolJson.ReadArguments<SourceContextArguments>(arguments.Span);
        if (call.Excerpts.Count is 0 or > MaxExcerpts || call.Excerpts.Any(static excerpt => excerpt.Start < 1 || excerpt.End < excerpt.Start))
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, $"A capsule has 1 to {MaxExcerpts} excerpts, each from line start to line end, start at least 1.");
        }

        int left = Math.Clamp(call.MaxChars ?? DefaultChars, MinChars, MaxChars);
        int chars = 0;
        var excerpts = new List<Excerpt>(call.Excerpts.Count);
        foreach (ExcerptRequest asked in call.Excerpts)
        {
            Excerpt excerpt = await ReadAsync(context, asked, cancellationToken).ConfigureAwait(false);
            if (excerpt.Text.Length > left)
            {
                excerpt = Cut(excerpt, left);
            }

            left -= excerpt.Text.Length;
            chars += excerpt.Text.Length;
            excerpts.Add(excerpt);
        }

        return ToolOutcome.Read(new SourceContextData(excerpts, chars));
    }

    private static async Task<Excerpt> ReadAsync(ToolContext context, ExcerptRequest asked, CancellationToken cancellationToken)
    {
        string path = WorkspaceWalker.Normalize(asked.Path)!;
        FileStream file;
        try
        {
            file = context.Workspace.OpenRead(asked.Path);
        }
        catch (WorkspacePathException absent) when (absent.Code == ErrorCodes.PathNotFound)
        {
            return new Excerpt(path, "missing", null, null, string.Empty, Truncated: false);
        }

        byte[] content;
        await using (file.ConfigureAwait(false))
        {
            if (file.Length > MaxFileBytes)
            {
                return new Excerpt(path, "invalid", null, null, string.Empty, Truncated: false);
            }

            content = new byte[file.Length];
            await file.ReadExactlyAsync(content, cancellationToken).ConfigureAwait(false);
        }

        string reference = $"file:{path}@sha256:{ExpectedDigest.Hex(new Sha256Digest(SHA256.HashData(content)))}";
        string text;
        try
        {
            text = TextFile.LooksBinary(content) ? throw new DecoderFallbackException() : Strict.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            return new Excerpt(path, "invalid", reference, null, string.Empty, Truncated: false);
        }

        string[] lines = text.Split('\n');
        int count = text.EndsWith('\n') ? lines.Length - 1 : lines.Length;
        if (asked.Start > count)
        {
            return new Excerpt(path, "invalid", reference, null, string.Empty, Truncated: false);
        }

        int end = Math.Min(asked.End, count);
        string shown = string.Join('\n', lines[(asked.Start - 1)..end].Select(static line => line.TrimEnd('\r')));
        return new Excerpt(path, "current", reference, string.Create(CultureInfo.InvariantCulture, $"{asked.Start}-{end}"), shown, Truncated: false);
    }

    /// <summary>The excerpt cut at the last line that fits in <paramref name="left"/> characters; no text when none does.</summary>
    private static Excerpt Cut(Excerpt excerpt, int left)
    {
        int lastBreak = left <= 0 ? -1 : excerpt.Text.LastIndexOf('\n', Math.Min(left, excerpt.Text.Length - 1));
        if (lastBreak <= 0 || excerpt.Lines is null)
        {
            return excerpt with { Lines = null, Text = string.Empty, Truncated = true };
        }

        string kept = excerpt.Text[..lastBreak];
        int first = int.Parse(excerpt.Lines[..excerpt.Lines.IndexOf('-', StringComparison.Ordinal)], CultureInfo.InvariantCulture);
        int shownLines = kept.Count(static one => one == '\n') + 1;
        return excerpt with { Lines = string.Create(CultureInfo.InvariantCulture, $"{first}-{first + shownLines - 1}"), Text = kept, Truncated = true };
    }
}
