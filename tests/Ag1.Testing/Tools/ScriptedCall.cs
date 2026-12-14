using System.Text.Json;
using Ag1.Domain.Ports;
using Ag1.Domain.Tools;

namespace Ag1.Testing.Tools;

/// <summary>One call as a scripted tool host receives it: the call, its arguments parsed, and where its output goes.</summary>
/// <param name="Call">The call the kernel sent.</param>
/// <param name="Arguments">The call's arguments as JSON.</param>
/// <param name="Output">The sink for output chunks.</param>
/// <param name="Cancellation">Cancelled when the kernel withdraws the call.</param>
public sealed record ScriptedCall(ToolHostCall Call, JsonElement Arguments, IToolOutputSink Output, CancellationToken Cancellation)
{
    /// <summary>The value of a string argument; null when the call does not give it.</summary>
    public string? Text(string name) =>
        Arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Whether the call is the dry run of a file change.</summary>
    public bool IsPreview => Arguments.TryGetProperty("preview", out JsonElement preview) && preview.ValueKind == JsonValueKind.True;
}
