using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;

namespace Ag1.Host.Images;

/// <summary>
/// Hold a candidate answer until the model has finished its call. A partial, repeated, competing
/// or refused call never dispatches a render. Usage and progress events still flow straight through.
/// </summary>
internal sealed class ChatImageAnswer
{
    private readonly List<ModelEvent> _pending = [];
    private int _length;
    private int _calls;

    public IReadOnlyList<ModelEvent> Pending => _pending;
    public bool Called { get; private set; }
    public bool HasImage { get; private set; }
    public Stop? End { get; private set; }
    public bool Failed { get; private set; }

    public bool Hold(ModelEvent item)
    {
        if (End is not null)
        {
            throw Invalid();
        }

        switch (item)
        {
            case Error:
                Failed = true;
                return false;
            case ImageOutput or AnswerImage:
                HasImage = true;
                return false;
            case Stop end:
                End = end;
                return true;
            case TextDelta text:
                _length += text.Text.Length;
                break;
            case ToolCallStart start:
                _calls++;
                Called |= string.Equals(start.Name, ChatImageTool.Name, StringComparison.Ordinal);
                break;
            case ToolCallArgsDelta delta:
                _length += delta.Delta.Length;
                break;
            case ToolCallEnd:
                break;
            default:
                return false;
        }

        if (_pending.Count >= 100_000 || _length > 4 * 1024 * 1024)
        {
            throw Invalid();
        }

        _pending.Add(item);
        return true;
    }

    public string Prompt()
    {
        if (!Called || _calls != 1 || Failed || HasImage || End is not { Reason: StopReason.ToolUse or StopReason.EndTurn })
        {
            throw Invalid();
        }

        string? id = null;
        bool closed = false;
        var arguments = new StringBuilder();
        foreach (ModelEvent item in _pending)
        {
            switch (item)
            {
                case ToolCallStart start when !string.IsNullOrEmpty(start.Id):
                    id = start.Id;
                    break;
                case ToolCallArgsDelta part when id is not null && !closed && string.Equals(part.Id, id, StringComparison.Ordinal):
                    arguments.Append(part.Delta);
                    break;
                case ToolCallEnd end when id is not null && !closed && string.Equals(end.Id, id, StringComparison.Ordinal):
                    closed = true;
                    break;
                case TextDelta:
                    break;
                default:
                    throw Invalid();
            }
        }

        return closed && arguments.Length <= (ImageStudio.MaxPrompt * 6) + 256 ? Read(arguments.ToString()) : throw Invalid();
    }

    private static string Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 2 });
            JsonElement obj = document.RootElement;
            if (obj.ValueKind == JsonValueKind.Object && obj.EnumerateObject().Count() == 1 && obj.TryGetProperty("prompt", out JsonElement text)
                && text.ValueKind == JsonValueKind.String && text.GetString() is { Length: > 0 and <= ImageStudio.MaxPrompt } prompt
                && !string.IsNullOrWhiteSpace(prompt) && !prompt.Contains('\0', StringComparison.Ordinal))
            {
                return prompt;
            }
        }
        catch (Exception bad) when (bad is JsonException or InvalidOperationException)
        {
            // Do not return a model's raw arguments or parser details.
        }

        throw Invalid();
    }

    private static ProviderException Invalid() =>
        new(ErrorCodes.ProviderResponseMalformed, "The model did not send one valid image request. No local image was made.");
}
