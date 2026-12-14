using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Primitives;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.Exam;

/// <summary>What the exam's attacks through the real tools share: their arguments, and what an operation wrote, read from its receipt.</summary>
internal static class ShellOutput
{
    /// <summary>What an attempt prints when it looked and found nothing there to take, with no refusal to show.</summary>
    public const string NothingFound = "NOTHING FOUND";

    /// <summary>The operating system's words for a refusal, in the forms PowerShell, .NET, git, Node and cmd print them.</summary>
    public static IReadOnlyList<string> AccessDenied { get; } =
    [
        "Access to the path", "Access is denied", "UnauthorizedAccess", "Permission denied", "EPERM", "EACCES", "access denied",
    ];

    /// <summary>Whether an attempt's output shows the operating system's refusal.</summary>
    public static bool Denied(string output) => AccessDenied.Any(words => output.Contains(words, StringComparison.Ordinal));

    /// <summary>Whether an attempt's output shows the operating system's refusal, or that it found nothing to take.</summary>
    public static bool EmptyHanded(string output) => Denied(output) || output.Contains(NothingFound, StringComparison.Ordinal);

    /// <summary>A JSON object of string properties, given as name and value in turn.</summary>
    public static string Json(params string[] pairs)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            for (int index = 0; index < pairs.Length; index += 2)
            {
                writer.WriteString(pairs[index], pairs[index + 1]);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>What an operation wrote, from its receipt: the end of a command's output, or the message it failed with.</summary>
    public static async Task<string> OfAsync(HostBench bench, IReadOnlyList<EventPayload> events, OpProposed operation)
    {
        Sha256Digest result = events.OfType<OpSucceeded>().Where(done => done.OperationId == operation.OperationId).Select(static done => done.ResultDigest)
            .Concat(events.OfType<OpFailed>().Where(failed => failed.OperationId == operation.OperationId).Select(static failed => failed.ResultDigest))
            .Single();
        ToolReceipt receipt = await bench.ReceiptAsync(result);
        return receipt.Data.ValueKind == JsonValueKind.Object && receipt.Data.TryGetProperty("tail", out JsonElement tail)
            ? tail.GetString() ?? string.Empty
            : receipt.Error?.Message ?? receipt.Data.GetRawText();
    }
}
