using System.Buffers;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Preview;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Preview;

/// <summary>
/// <c>mockup</c>, run by the Kernel over the session's preview port (the owner's request of 2026-12-10). The Host stores the mockup as the
/// next version of its name, outside the workspace, and the desktop shows it on the session's mockup board. It changes nothing of the
/// workspace, so every level runs it unasked; and what it shows is the model's own content, so unlike <c>preview</c> it taints nothing.
/// What the board's frames reached for and the pane refused is journaled in the operation, as for <c>preview</c>. Its result carries, beside
/// the words for the model, the mockup's name, version, title and size, for the conversation's card.
/// </summary>
internal sealed class MockupCalls(ExecutionScope scope)
{
    /// <summary>The member of the result that names the mockup shown, for the conversation's card.</summary>
    public const string MockupMember = "mockup";

    /// <summary>Stores and shows one mockup, and makes the operation's events: the requests its frame was refused, and nothing else.</summary>
    public async Task<KernelPlan> RunAsync(OperationRecord operation, JsonElement arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        IPreview preview = scope.Ports.Preview ?? throw new ToolException(ErrorCodes.PreviewUnavailable, PreviewCalls.NoDesktop);
        var order = new MockupOrder(
            Text(arguments, "name") ?? string.Empty,
            Text(arguments, "html") ?? string.Empty,
            Text(arguments, "title") is { Length: > 0 } title ? title : null,
            Number(arguments, "width"),
            Number(arguments, "height"));
        MockupShown shown;
        try
        {
            shown = await preview.ShowMockupAsync(order, cancellationToken).ConfigureAwait(false);
        }
        catch (Ag1Exception failed) when (failed is not ToolException)
        {
            // Whatever the Host could not do is the call's plain failure, never a fault of the session.
            throw new ToolException(failed.Code, failed.Message, failed);
        }

        List<EventPayload> events = await PreviewCalls.RefusedAsync(scope, operation, shown.Blocked).ConfigureAwait(false);
        return new KernelPlan(events, Data(order, shown));
    }

    private static JsonElement Data(MockupOrder order, MockupShown shown)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("source", MockupMember);
            writer.WriteString("text", shown.Text);
            writer.WriteStartObject(MockupMember);
            writer.WriteString("name", order.Name);
            if ((shown.Title ?? order.Title) is { } title)
            {
                writer.WriteString("title", title);
            }

            writer.WriteNumber("version", shown.Version);
            writer.WriteNumber("width", shown.Width);
            writer.WriteNumber("height", shown.Height);
            writer.WriteBoolean("measured", shown.Measured);
            writer.WriteBoolean("shown", shown.Shown);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }

    private static int? Number(JsonElement arguments, string name) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int number) ? number : null;

    private static string? Text(JsonElement arguments, string name) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
