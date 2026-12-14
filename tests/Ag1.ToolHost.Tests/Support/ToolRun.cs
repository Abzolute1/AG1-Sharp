using Ag1.Contracts.Tools;
using Ag1.Domain.Tools;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Support;

/// <summary>What one tool run returned: the result as the Host would receive it.</summary>
/// <param name="Status">How it ended.</param>
/// <param name="ExitCode">The exit code of a command.</param>
/// <param name="Receipt">The receipt.</param>
/// <param name="Streams">Every output stream, reassembled from its chunks.</param>
/// <param name="Text">What the model would be shown.</param>
internal sealed record ToolRun(ToolStatus Status, int? ExitCode, ToolReceipt Receipt, IReadOnlyDictionary<string, byte[]> Streams, string Text)
{
    /// <summary>The tool's own result data.</summary>
    public T Data<T>()
        where T : class =>
        ToolJson.ReadData<T>(Receipt.Data) ?? throw new InvalidOperationException($"The receipt does not hold {typeof(T).Name}: {Receipt.Data.GetRawText()}");

    /// <summary>The error code of a failed run; empty when it did not fail.</summary>
    public string ErrorCode => Receipt.Error?.Code ?? string.Empty;
}
