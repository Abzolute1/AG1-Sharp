using System.Text.Json;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// One IPC message: <c>{ "v": 1, "kind": …, "id": "&lt;decimal uint64&gt;", "method": …?, "body": { … }? }</c>
/// (design spec §7.5). The version is always 1 and is added and checked by <see cref="EnvelopeCodec"/>.
/// </summary>
/// <param name="Kind">The message kind.</param>
/// <param name="Id">Correlates a request with its response, error or cancel.</param>
/// <param name="Method">The method or event name; required for a request.</param>
/// <param name="Body">The message body, always a JSON object; required for hello, hello_ack and error.</param>
public sealed record Envelope(EnvelopeKind Kind, ulong Id, string? Method = null, JsonElement? Body = null);
