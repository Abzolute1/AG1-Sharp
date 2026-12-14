using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// What the review tests share (2026-12-10): the calls of a review and of a verdict, a bench whose <c>read</c> numbers its lines as the real
/// tool does.
/// </summary>
internal static class ReviewBench
{
    /// <summary>A call of <c>check</c> asking for the review.</summary>
    public static IReadOnlyList<ModelEvent> AskForReview() => CheckBench.Call("check", """{"kind":"review"}""");

    /// <summary>A call of <c>verdict</c> with <paramref name="findings"/> and <paramref name="checkedEntries"/>, each an entry's JSON.</summary>
    public static IReadOnlyList<ModelEvent> Verdict(IEnumerable<string> findings, IEnumerable<string> checkedEntries) =>
        CheckBench.Call("verdict", "{\"findings\":[" + string.Join(',', findings) + "],\"checked\":[" + string.Join(',', checkedEntries) + "]}");

    /// <summary>One entry of a verdict, as JSON.</summary>
    public static string Entry(string requirement, string requirementAt, string evidence, string evidenceAt, string? command = null, string? difference = null)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("requirement", requirement);
            writer.WriteString("requirementAt", requirementAt);
            writer.WriteString("evidence", evidence);
            writer.WriteString("evidenceAt", evidenceAt);
            if (command is not null)
            {
                writer.WriteString("command", command);
            }

            if (difference is not null)
            {
                writer.WriteString("difference", difference);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>The text of the blob <paramref name="digest"/>.</summary>
    public static async Task<string> TextAsync(KernelBench bench, Sha256Digest digest)
    {
        await using Stream content = await bench.Writer.Blobs.OpenReadAsync(digest, TestContext.Current.CancellationToken);
        using var reader = new StreamReader(content, Encoding.UTF8);
        return await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A bench in the autonomous mode whose <c>read</c> numbers its lines.</summary>
    public static async Task<KernelBench> CreateAsync(ReactiveModel model)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        ScriptedToolHost tools = bench.Tools;
        tools.On("read", call => ValueTask.FromResult(Numbered(tools, call)));
        return bench;
    }

    /// <summary>The result of <c>read</c> as the real tool gives it: each line of the window numbered, <c>"     12\tthe line"</c>.</summary>
    private static ToolHostResult Numbered(ScriptedToolHost tools, ScriptedCall call)
    {
        string path = call.Text("path")!;
        if (!tools.Files.TryGetValue(path, out string? content))
        {
            return ScriptedToolHost.Failed(call, Domain.Errors.ErrorCodes.PathNotFound, $"'{path}' does not exist.");
        }

        int offset = call.Arguments.TryGetProperty("offset", out JsonElement first) ? first.GetInt32() : 1;
        int limit = call.Arguments.TryGetProperty("limit", out JsonElement most) ? most.GetInt32() : 2000;
        string[] lines = content.Split('\n');
        var text = new StringBuilder();
        for (int number = offset; number < offset + limit && number <= lines.Length; number++)
        {
            text.Append(CultureInfo.InvariantCulture, $"{number,6}\t{lines[number - 1]}\n");
        }

        string data = CognitionData(path, ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(content)), lines.Length, offset, text.ToString());
        return ScriptedToolHost.Succeeded(call, data);
    }

    private static string CognitionData(string path, string sha256, int total, int offset, string text)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("path", path);
            writer.WriteString("sha256", sha256);
            writer.WriteNumber("bytes", Encoding.UTF8.GetByteCount(text));
            writer.WriteNumber("firstLine", offset);
            writer.WriteNumber("lineCount", text.Count(static c => c == '\n'));
            writer.WriteNumber("totalLines", total);
            writer.WriteBoolean("truncated", false);
            writer.WriteNull("nextOffset");
            writer.WriteString("text", text);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
