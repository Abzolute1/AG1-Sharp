using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>Model calls and the artifact pages, listings, and byte offsets in their responses.</summary>
internal static class ArtifactScript
{
    private static int _calls;

    public static string Lines(int count) => string.Join('\n', Enumerable.Range(1, count).Select(static n => n == 150 ? "the needle é is here" : string.Create(CultureInfo.InvariantCulture, $"line {n} of the notes")));

    public static IReadOnlyList<ModelEvent> Call(string tool, string arguments) =>
        ModelScript.Call(("a" + Interlocked.Increment(ref _calls).ToString(CultureInfo.InvariantCulture), tool, arguments));

    /// <summary>The tool result the model saw in request <paramref name="request"/>, as JSON.</summary>
    public static JsonDocument Result(ReactiveModel model, int request)
    {
        string content = Text(model, request);
        return JsonDocument.Parse(content[content.IndexOf('{', StringComparison.Ordinal)..(content.LastIndexOf('}') + 1)]);
    }

    /// <summary>The last tool result of request <paramref name="request"/> as the model saw it, inside its envelope.</summary>
    public static string Text(ReactiveModel model, int request)
    {
        string content = model.Requests[request].Messages.OfType<ToolResultMessage>().Last().Content;
        int open = content.IndexOf("artifact art_", StringComparison.Ordinal);
        return open >= 0 ? content[open..] : content;
    }

    /// <summary>The byte offset just inside the "é" of the whole page the last result shows.</summary>
    public static int InsideTheAccent(ModelRequest request)
    {
        string content = request.Messages.OfType<ToolResultMessage>().Last().Content;
        string text = content[(content.IndexOf('\n', content.IndexOf("artifact art_", StringComparison.Ordinal)) + 1)..];
        return Encoding.UTF8.GetByteCount(text[..text.IndexOf('é', StringComparison.Ordinal)]) + 1;
    }

    public static (string Result, string Payload) ResultAndPayload(ModelRequest request)
    {
        string content = request.Messages.OfType<ToolResultMessage>().Last().Content;
        using JsonDocument listed = JsonDocument.Parse(content[content.IndexOf('{', StringComparison.Ordinal)..(content.LastIndexOf('}') + 1)]);
        JsonElement[] all = [.. listed.RootElement.GetProperty("artifacts").EnumerateArray()];
        return (
            all.First(static one => string.Equals(one.GetProperty("kind").GetString(), "result", StringComparison.Ordinal) && string.Equals(one.GetProperty("tool").GetString(), "read", StringComparison.Ordinal)).GetProperty("id").GetString()!,
            all.First(static one => string.Equals(one.GetProperty("kind").GetString(), "payload", StringComparison.Ordinal)).GetProperty("id").GetString()!);
    }

    /// <summary>The artifacts of the read results a list names.</summary>
    public static IEnumerable<string> ReadResults(ModelRequest request)
    {
        string content = request.Messages.OfType<ToolResultMessage>().Last().Content;
        using JsonDocument listed = JsonDocument.Parse(content[content.IndexOf('{', StringComparison.Ordinal)..(content.LastIndexOf('}') + 1)]);
        return [.. listed.RootElement.GetProperty("artifacts").EnumerateArray()
            .Where(static one => string.Equals(one.GetProperty("tool").GetString(), "read", StringComparison.Ordinal))
            .Select(static one => one.GetProperty("id").GetString()!)];
    }
}
