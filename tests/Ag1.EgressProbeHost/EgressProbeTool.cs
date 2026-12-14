using System.Buffers;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Execution;

namespace Ag1.EgressProbeHost;

/// <summary>
/// <c>egress_probe {url, method?, headers?, body?, maxBytes?}</c>: the probe-only tool of design spec §7.6
/// ("Which tools", revision 8). It asks the Host to make one request and reports what came of it. It exists only in
/// a tool host that the tests publish; the shipped tool host and the default catalog do not have it.
/// </summary>
internal sealed class EgressProbeTool : ITool
{
    /// <summary>The tool's name.</summary>
    public const string ToolName = "egress_probe";

    /// <summary>How much of a body the tool's result shows, at most.</summary>
    public const int ShownBytes = 4 * 1024;

    private const int DefaultMaxBytes = 1024 * 1024;

    public string Name => ToolName;

    public async ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        if (context.Egress is not { } egress)
        {
            throw new ToolException(ErrorCodes.EgressNotInOperation, "This tool host has no channel to the Host.");
        }

        using JsonDocument document = JsonDocument.Parse(arguments);
        JsonElement call = document.RootElement;
        var fetch = new EgressFetchBody(
            context.Operation,
            Text(call, "method") ?? "GET",
            Text(call, "url") ?? string.Empty,
            [.. Headers(call)],
            call.TryGetProperty("maxBytes", out JsonElement max) ? max.GetInt32() : DefaultMaxBytes,
            Text(call, "body"));

        EgressOutcome outcome = await egress.FetchAsync(fetch, cancellationToken).ConfigureAwait(false);
        if (outcome.Refusal is { } refusal)
        {
            return ToolOutcome.Failed(new ToolFailure(refusal.Code, ClassOf(refusal.Code), refusal.Message), data: Data(writer => writer.WriteString("refused", refusal.Code)));
        }

        EgressFetchResultBody result = outcome.Result!;
        string? location = result.Headers.FirstOrDefault(static header => string.Equals(header.Name, "Location", StringComparison.OrdinalIgnoreCase))?.Value;
        return new ToolOutcome(ToolStatus.Succeeded, EffectCertainty.None, Data(writer =>
        {
            writer.WriteNumber("status", result.Status);
            writer.WriteNumber("bytes", result.Bytes);
            writer.WriteString("sha256", result.Sha256.ToString());
            writer.WriteBoolean("truncated", result.Truncated);
            if (location is not null)
            {
                writer.WriteString("location", location);
            }

            writer.WriteBase64String("shown", outcome.Body.AsSpan(0, Math.Min(outcome.Body.Length, ShownBytes)));
        }));
    }

    private static string? Text(JsonElement call, string name) =>
        call.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static IEnumerable<EgressHeaderBody> Headers(JsonElement call) =>
        call.TryGetProperty("headers", out JsonElement headers) && headers.ValueKind == JsonValueKind.Array
            ? headers.EnumerateArray().Select(static header => new EgressHeaderBody(header.GetProperty("name").GetString()!, header.GetProperty("value").GetString()!))
            : [];

    /// <summary>The class a refusal's code has in the catalogue of codes.</summary>
    private static ErrorClass ClassOf(string code) =>
        new[] { ErrorCodes.MethodUnavailable, ErrorCodes.EgressNotInOperation, ErrorCodes.EgressOutsideOperation, ErrorCodes.EgressSchemeDenied, ErrorCodes.EgressAddressLiteral, ErrorCodes.EgressPrivateAddress, ErrorCodes.EgressNotAllowed, ErrorCodes.EgressLimitExceeded, ErrorCodes.EgressNameNotResolved, ErrorCodes.EgressConnectFailed, ErrorCodes.EgressTransferFailed, ErrorCodes.EgressRequestInvalid, ErrorCodes.EgressNameNotPublic }
            .Where(known => string.Equals(known.Value, code, StringComparison.Ordinal))
            .Select(static known => (ErrorClass?)known.Class)
            .FirstOrDefault() ?? ErrorClass.External;

    private static JsonElement Data(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }
}
