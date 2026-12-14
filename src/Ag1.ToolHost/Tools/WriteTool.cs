using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Security.Windows.Paths;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// <c>write</c>: creates a file or replaces its whole content, if it is in the state the call expects (design spec P3.4
/// contract 8). A new file is UTF-8. A file that is text keeps its encoding and byte order mark, and its line endings
/// when they are all alike (audit T7); a file in a legacy code page becomes UTF-8, and the result says so.
/// </summary>
internal sealed class WriteTool : ITool
{
    public string Name => ToolNames.Write;

    public ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        WriteArguments call = ToolJson.ReadArguments<WriteArguments>(arguments.Span);
        if (!ExpectedDigest.TryParse(call.ExpectedSha256, out Sha256Digest? expected))
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "expectedSha256 is 64 lowercase hex digits (the sha256 read returned) or the word absent for a new file.");
        }

        byte[]? current = FileChange.ReadCurrent(context.Workspace, call.Path);
        (string content, byte[] updated, WriteData shape) = Encode(call.Content, current);
        if (updated.Length > WorkspaceHandle.MaxWriteBytes)
        {
            throw new WorkspacePathException(ErrorCodes.PathLimitExceeded, $"A write is at most {WorkspaceHandle.MaxWriteBytes} bytes; this content is {updated.Length}. Nothing was changed.");
        }

        Sha256Digest? found = current is null ? null : Sha256Digest.Compute(current);
        JsonElement data = ToolJson.WriteData(shape with { Preview = call.Preview == true, Bytes = updated.Length });
        return found != expected
            ? ValueTask.FromResult(FileChange.Conflict(call.Path, found, expected, data))
            : FileChange.ApplyAsync(context, call.Path, current, updated, Diff(call.Path, current, content), call.Preview == true, data, cancellationToken);
    }

    /// <summary>The content as it will be written, its bytes, and what the result says of them.</summary>
    private static (string Content, byte[] Bytes, WriteData Shape) Encode(string content, byte[]? current)
    {
        if (current is null || TextFile.LooksBinary(current))
        {
            return (content, TextFile.Encode(content, TextEncoding.Utf8), new WriteData(false, Created: current is null, 0));
        }

        if (!TextFile.TryDecode(current, out string before, out TextEncoding encoding))
        {
            return (content, TextFile.Encode(content, TextEncoding.Utf8), new WriteData(false, Created: false, 0, Reencoded: true));
        }

        // The model sees lines without their endings, so the file's own endings are kept when they are all alike.
        string normal = EndedText.Normalize(content);
        bool windows = EndingsOf(before) == true;
        string written = EndingsOf(before) switch
        {
            true => normal.Replace("\n", "\r\n", StringComparison.Ordinal),
            false => normal,
            null => content,
        };

        return (written, TextFile.Encode(written, encoding), new WriteData(false, Created: false, 0, encoding == TextEncoding.Utf8 ? null : encoding.Name, windows));
    }

    /// <summary>True when every line break of <paramref name="text"/> is a carriage return and a line feed, false when every one is a line feed alone, null when it has none or both.</summary>
    private static bool? EndingsOf(string text)
    {
        int feeds = 0;
        int windows = 0;
        for (int index = text.IndexOf('\n', StringComparison.Ordinal); index >= 0; index = text.IndexOf('\n', index + 1))
        {
            feeds++;
            windows += index > 0 && text[index - 1] == '\r' ? 1 : 0;
        }

        return feeds == 0 || (windows > 0 && windows < feeds) ? null : windows == feeds;
    }

    /// <summary>The diff from the file as it is to the new content. A file that is not text has no lines to compare, so the new content is shown whole.</summary>
    private static string Diff(string path, byte[]? current, string content)
    {
        if (current is null || (!TextFile.LooksBinary(current) && TextFile.TryDecode(current, out _, out _)))
        {
            string? before = current is null ? null : TextFile.DecodeForDisplay(current);
            return UnifiedDiff.Create(path, before, content);
        }

        string added = UnifiedDiff.Create(path, before: null, content);
        return $"--- a/{FileChange.Display(path)} (not text, {current.Length} bytes; replaced whole)\n" + added[(added.IndexOf('\n', StringComparison.Ordinal) + 1)..];
    }
}
