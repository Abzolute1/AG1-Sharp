using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Contracts.Tools;

// What a tool host reports about one execution (design spec §7.5 tool.result). A receipt is canonical JSON of
// at most 1 MiB. Bulk content travels beside it as named output streams, which the Host stores as blobs; the
// receipt names each stream's length and digest, so it can be checked against what arrived.

/// <summary>The names of the output streams a tool may send.</summary>
public static class ToolStreams
{
    /// <summary>The merged standard output and standard error of a command.</summary>
    public const string Output = "output";

    /// <summary>The unified diff of a file change.</summary>
    public const string Diff = "diff";

    /// <summary>The bytes of a file as they were before it was replaced.</summary>
    public const string Before = "before";
}

/// <summary>Why a tool could not do what was asked.</summary>
/// <param name="Code">The stable error code, for example <c>AG1-PTH-008</c>.</param>
/// <param name="Class">The error's class.</param>
/// <param name="Message">One line for the model and the user.</param>
public sealed record ToolFailure(string Code, ErrorClass Class, string Message)
{
    /// <summary>The failure an exception describes.</summary>
    public static ToolFailure From(Ag1Exception error) => new(error.Code.Value, error.Class, error.Message);
}

/// <summary>The file a tool changed, or would change.</summary>
/// <param name="Path">The path relative to the workspace root.</param>
/// <param name="Before">The digest of the file before; null when there was no file.</param>
/// <param name="After">The digest of the file afterwards, or the one the change intends; null when there is none.</param>
public sealed record TargetChange(string Path, Sha256Digest? Before, Sha256Digest? After);

/// <summary>One output stream as the tool sent it.</summary>
/// <param name="Name">The stream's name.</param>
/// <param name="Bytes">Its total length.</param>
/// <param name="Sha256">The digest of all of it.</param>
public sealed record StreamSummary(string Name, long Bytes, Sha256Digest Sha256);

/// <summary>The receipt of one tool execution.</summary>
/// <param name="Tool">The tool that ran.</param>
/// <param name="Effect">Whether anything outside the tool host changed: <c>None</c> or <c>Committed</c>.</param>
/// <param name="Error">Why it failed; null when it did what was asked.</param>
/// <param name="Target">The file it changed or would change, for tools that change one.</param>
/// <param name="Streams">The output streams it sent.</param>
/// <param name="Data">The tool's own result.</param>
public sealed record ToolReceipt(
    string Tool,
    EffectCertainty Effect,
    ToolFailure? Error,
    TargetChange? Target,
    IReadOnlyList<StreamSummary> Streams,
    JsonElement Data)
{
    /// <summary>The reported process exit code of a foreground shell command. A missing code is unknown.</summary>
    public int? ShellExitCode() =>
        string.Equals(Tool, "shell", StringComparison.Ordinal) && Data.ValueKind == JsonValueKind.Object
            && Data.TryGetProperty("exitCode", out JsonElement code) && code.ValueKind == JsonValueKind.Number
            && code.TryGetInt32(out int value) ? value : null;

    /// <summary>The summary of the stream called <paramref name="name"/>, or null when the tool sent none.</summary>
    public StreamSummary? FindStream(string name) =>
        Streams.FirstOrDefault(stream => string.Equals(stream.Name, name, StringComparison.Ordinal));
}
