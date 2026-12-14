using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Domain.Errors;

namespace Ag1.Kernel.Skills;

/// <summary>
/// The part of a skill's text a read or an invocation gives (skills of 2026-12-10): whole lines from <see cref="FirstLine"/>, at most
/// <see cref="SkillBudgets.ReadBytes"/> of them, and where the rest begins; never cut silently. It is what a read's receipt and an owner's
/// block hold, so the model is shown the same words live and when the history is rebuilt.
/// </summary>
/// <param name="Name">The skill.</param>
/// <param name="From">Where it lives.</param>
/// <param name="Digest">The digest of its folder.</param>
/// <param name="File">The file read below its folder; null for its instructions.</param>
/// <param name="Files">Its other files, for its instructions; empty for a file.</param>
/// <param name="FirstLine">The first line given, from 1.</param>
/// <param name="LineCount">How many lines were given.</param>
/// <param name="TotalLines">How many lines there are.</param>
/// <param name="Commands">How many commands its text asks to be run before it is read; none was run.</param>
/// <param name="Text">The lines given, joined by line feeds.</param>
public sealed record SkillText(string Name, string From, string Digest, string? File, IReadOnlyList<string> Files, int FirstLine, int LineCount, int TotalLines, int Commands, string Text)
{
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>What <c>${CLAUDE_SKILL_DIR}</c> in the skill's text names.</summary>
    public const string DirectoryVariable = "${CLAUDE_SKILL_DIR}";

    /// <summary>Where the skill's folder is inside the sandbox for the session; null when it was not staged.</summary>
    public string? Directory { get; init; }

    /// <summary>The line the rest begins at; null when every line from <see cref="FirstLine"/> on was given.</summary>
    public int? NextOffset => FirstLine + LineCount <= TotalLines ? FirstLine + LineCount : null;

    /// <summary>The UTF-8 bytes of the lines given.</summary>
    public long Bytes => Encoding.UTF8.GetByteCount(Text);

    /// <summary>
    /// The part of <paramref name="lookup"/>'s file a read with <paramref name="offset"/> and <paramref name="limit"/> gives: for its
    /// <c>SKILL.md</c>, its instructions after the front matter.
    /// </summary>
    /// <exception cref="ToolException">The file is not text, or the offset is past its end.</exception>
    public static SkillText Serve(SkillLookup lookup, int? offset, int? limit)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        string text;
        int commands = 0;
        try
        {
            text = Strict.GetString(lookup.Bytes.Span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? lookup.Bytes.Span[3..] : lookup.Bytes.Span);
        }
        catch (DecoderFallbackException notText)
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, SkillRefusals.NotText(lookup.Name, lookup.File), notText);
        }

        if (lookup.File is null)
        {
            SkillDocument document = SkillDocument.Parse(lookup.Name, lookup.Bytes.Span, out string? problem)
                ?? throw new ToolException(ErrorCodes.SkillUnusable, SkillRefusals.Of(lookup with { State = SkillLookupState.Unusable, Problem = problem }));
            text = document.Body;
            commands = document.Commands;
            if (lookup.Directory is { } directory)
            {
                // Claude Code's variable for the skill's own folder becomes where the folder is inside the sandbox (skills of 2026-12-10).
                text = text.Replace(DirectoryVariable, directory, StringComparison.Ordinal);
            }
        }

        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n');
        int total = lines is [""] ? 0 : lines.Length;
        int first = offset ?? 1;
        if (first > Math.Max(total, 1))
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, string.Create(CultureInfo.InvariantCulture, $"skill:{lookup.Name}{(lookup.File is { } file ? "/" + file : string.Empty)} has {total} lines; offset {first} is past its end. Read it from offset 1."));
        }

        var given = new StringBuilder();
        int count = 0;
        long used = 0;
        int most = limit ?? 2_000;
        for (int at = first - 1; at < total && count < most; at++)
        {
            int bytes = Encoding.UTF8.GetByteCount(lines[at]) + (count == 0 ? 0 : 1);
            if (count > 0 && used + bytes > SkillBudgets.ReadBytes)
            {
                break;
            }

            given.Append(count == 0 ? string.Empty : "\n").Append(Fit(lines[at]));
            used += bytes;
            count++;
        }

        return new SkillText(lookup.Name, lookup.From, lookup.Digest ?? string.Empty, lookup.File, lookup.File is null ? lookup.Files : [], first, count, total, commands, given.ToString())
        {
            Directory = lookup.File is null ? lookup.Directory : null,
        };
    }

    /// <summary>A line longer than one read gives, cut where its last whole character within the limit ends; a skill's lines seldom are.</summary>
    private static string Fit(string line)
    {
        if (Encoding.UTF8.GetByteCount(line) <= SkillBudgets.ReadBytes)
        {
            return line;
        }

        int chars = SkillBudgets.ReadBytes / 3;
        return line[..(char.IsHighSurrogate(line[chars - 1]) ? chars - 1 : chars)] + " [line cut]";
    }

    /// <summary>The text as a receipt's or a block's JSON.</summary>
    public JsonElement ToJson() => Execution.CognitionJson.Build(writer =>
    {
        writer.WriteString("skill", Name);
        writer.WriteString("from", From);
        writer.WriteString("sha256", Digest);
        if (File is { } file)
        {
            writer.WriteString("file", file);
        }

        writer.WriteStartArray("files");
        foreach (string one in Files)
        {
            writer.WriteStringValue(one);
        }

        writer.WriteEndArray();
        writer.WriteNumber("firstLine", FirstLine);
        writer.WriteNumber("lineCount", LineCount);
        writer.WriteNumber("totalLines", TotalLines);
        writer.WriteNumber("commands", Commands);
        if (Directory is { } directory)
        {
            writer.WriteString("directory", directory);
        }

        writer.WriteString("text", Text);
    });

    /// <summary>The text a receipt's or a block's JSON holds; null when it is not one.</summary>
    public static SkillText? FromJson(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("skill", out JsonElement name) || name.ValueKind != JsonValueKind.String || !SkillName.IsValid(name.GetString())
            || !data.TryGetProperty("text", out JsonElement text) || text.ValueKind != JsonValueKind.String
            || !data.TryGetProperty("files", out JsonElement files) || files.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        string? file = data.TryGetProperty("file", out JsonElement named) && named.ValueKind == JsonValueKind.String ? named.GetString() : null;
        return new SkillText(name.GetString()!, String(data, "from"), String(data, "sha256"), file, [.. files.EnumerateArray().Where(static one => one.ValueKind == JsonValueKind.String).Select(static one => one.GetString()!)], Number(data, "firstLine", 1), Number(data, "lineCount", 0), Number(data, "totalLines", 0), Number(data, "commands", 0), text.GetString()!)
        {
            Directory = String(data, "directory") is { Length: > 0 } directory ? directory : null,
        };
    }

    private static string String(JsonElement data, string name) =>
        data.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    private static int Number(JsonElement data, string name, int absent) =>
        data.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int number) ? number : absent;
}
