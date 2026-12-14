using System.Buffers;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Turns;

/// <summary>
/// The precondition of a <c>write</c> or <c>edit</c>: the file's sha256 as this session last read or wrote it, taken from the
/// session's own receipts. When the answer is recorded, a receipt-backed state supersedes a model-supplied sha256, which can be stale
/// after context restoration, but an explicit <c>absent</c> (the file is new) is kept as given; <c>absent</c> is used for a <c>write</c> that gives none of a path the session has neither read nor
/// written, and a value the model gave for a path the session has no state of is kept as it came. It is put into the call before the
/// answer is recorded, so the journal, the approval, the dry run and every later reading of the call carry the value that was
/// checked. The tool host still compares it with the file as it is, and a file changed by someone else is refused with its current
/// sha256. An <c>edit</c> of a path the session has no state of is left as it came, and refused for want of one.
/// </summary>
/// <remarks>
/// The recorded call is the call that runs (2026-12-10): its result is found again by the call's own arguments, while the turn runs and
/// after a restart. So the precondition is filled once, when the answer is recorded, and never again before the call runs, even when an
/// earlier call of the same answer changed or read the file: filling it in again at that point ran a call the model was then told had
/// not run (the dev regression of 2026-12-08, <c>59450bbd</c>), or, for an edit recorded with none, ran it and told the model it was
/// refused (review of 2026-12-10).
/// </remarks>
internal sealed class KnownStates
{
    /// <summary>The argument the precondition is given in.</summary>
    public const string Argument = "expectedSha256";

    private const string Absent = "absent";
    /// <summary>The tool whose precondition may be <c>absent</c>.</summary>
    public const string Write = "write";
    private const string Edit = "edit";
    private const string Read = "read";

    private readonly Dictionary<Sha256Digest, IReadOnlyList<(string Path, string Sha256)>> _known = [];

    /// <summary>
    /// <paramref name="response"/> with the precondition of each of its <c>write</c> and <c>edit</c> calls reconciled from
    /// <paramref name="record"/>; the same response when none needs a precondition.
    /// </summary>
    public async Task<ModelResponse> FillAsync(ModelResponse response, SessionRecord record, KernelPorts ports, CancellationToken cancellationToken)
    {
        if (!response.ToolCalls.Any(static call => Wants(call) is not null))
        {
            return response;
        }

        var blocks = new List<AssistantBlock>(response.Message.Blocks.Count);
        foreach (AssistantBlock block in response.Message.Blocks)
        {
            blocks.Add(block is ToolCallBlock call ? await ReconcileAsync(call, record, ports, cancellationToken).ConfigureAwait(false) : block);
        }

        return response with { Message = response.Message with { Blocks = blocks } };
    }

    /// <summary><paramref name="call"/> with its precondition from the session's newest state of its path, replacing a sha256 the model gave.</summary>
    private async Task<ToolCallBlock> ReconcileAsync(ToolCallBlock call, SessionRecord record, KernelPorts ports, CancellationToken cancellationToken)
    {
        if (Wants(call) is not { } arguments || Path(call.Name, arguments, ports.Catalog) is not { } path)
        {
            return call;
        }

        bool given = arguments.TryGetProperty(Argument, out JsonElement value);
        if (given && value.ValueKind == JsonValueKind.String && string.Equals(value.GetString(), Absent, StringComparison.Ordinal))
        {
            // "I am creating this file" is a statement a model makes reliably, unlike a sha256 (review of 2026-12-10): it stands, so a
            // model that forgot it already read or wrote the file is refused and told so, and nothing is overwritten.
            return call;
        }

        string state = await StateAsync(record.NewestOperations, ports.Blobs, path, cancellationToken).ConfigureAwait(false);
        if (state.Length > 0)
        {
            return call with { ArgumentsText = With(arguments, state) };
        }

        return !given && string.Equals(call.Name, Write, StringComparison.Ordinal) ? call with { ArgumentsText = With(arguments, Absent) } : call;
    }

    /// <summary>
    /// For a <c>write</c> that said its file was new (<c>absent</c>) and was refused because a file is there: a note that this session
    /// read or wrote that file before, by the operations proposed before <paramref name="refused"/>, and what to do; empty otherwise. It
    /// is found from the journal alone, so the model is told the same while the turn runs and after a restart.
    /// </summary>
    public async Task<string> CreatedOverAsync(SessionRecord record, IBlobStore blobs, IToolCatalog catalog, ToolCallBlock call, OperationId refused, CancellationToken cancellationToken)
    {
        if (!string.Equals(call.Name, Write, StringComparison.Ordinal)
            || Wants(call) is not { } arguments
            || !arguments.TryGetProperty(Argument, out JsonElement value)
            || value.ValueKind != JsonValueKind.String
            || !string.Equals(value.GetString(), Absent, StringComparison.Ordinal)
            || Path(call.Name, arguments, catalog) is not { } path)
        {
            return string.Empty;
        }

        IEnumerable<OperationRecord> earlier = record.NewestOperations.SkipWhile(operation => operation.Id != refused).Skip(1);
        string state = await StateAsync(earlier, blobs, path, cancellationToken).ConfigureAwait(false);
        return state.Length == 0
            ? string.Empty
            : $"note: {path} exists, and this session read or wrote it before (it last saw sha256 {state}); expectedSha256 absent says the file is new, "
                + "so nothing was written. Read it to see what it holds now, or leave expectedSha256 out to replace it with this content.\n";
    }

    /// <summary>The arguments of a <c>write</c> or <c>edit</c> call; null for any other call.</summary>
    private static JsonElement? Wants(ToolCallBlock call) =>
        (string.Equals(call.Name, Write, StringComparison.Ordinal) || string.Equals(call.Name, Edit, StringComparison.Ordinal))
            && call.Arguments is { ValueKind: JsonValueKind.Object } arguments
            ? arguments
            : null;

    /// <summary>
    /// The path the call names, or null when it cannot name one: as the catalog forgives it (2026-12-10), so <c>ws:/a.cs</c>
    /// or the absolute path of a file below the root finds the state of <c>a.cs</c>, and as given when the call does not
    /// prepare. This deliberately does not require the whole call to validate: a missing precondition is put in for the
    /// probe only, and the caller performs final catalog validation after reconstruction, since using that validation here
    /// could prevent a safe missing-precondition repair from ever reaching the final boundary.
    /// </summary>
    private static string? Path(string tool, JsonElement arguments, IToolCatalog catalog)
    {
        if (!arguments.TryGetProperty("path", out JsonElement given) || given.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        using JsonDocument probe = JsonDocument.Parse(With(arguments, Absent));
        if (!catalog.TryPrepare(tool, probe.RootElement, out PreparedToolCall? prepared, out _))
        {
            return given.GetString();
        }

        using JsonDocument canonical = JsonDocument.Parse(prepared.ArgsCanonical);
        return canonical.RootElement.TryGetProperty("path", out JsonElement forgiven) && forgiven.ValueKind == JsonValueKind.String ? forgiven.GetString() : given.GetString();
    }

    /// <summary>
    /// The sha256 the session last saw <paramref name="path"/> at, from its newest read, excerpt, write or edit that succeeded; empty
    /// when it has none.
    /// </summary>
    private async Task<string> StateAsync(IEnumerable<OperationRecord> newestFirst, IBlobStore blobs, string path, CancellationToken cancellationToken)
    {
        string wanted = Normal(path);
        foreach (OperationRecord operation in newestFirst)
        {
            if (operation is not { State: OperationState.Succeeded, ResultDigest: { } digest } || operation.Kind is not (Read or ShownTools.SourceContext or Write or Edit))
            {
                continue;
            }

            if (!_known.TryGetValue(digest, out IReadOnlyList<(string Path, string Sha256)>? files))
            {
                files = Files(operation.Kind, await ReceiptStore.LoadAsync(blobs, digest, cancellationToken).ConfigureAwait(false));
                _known[digest] = files;
            }

            foreach ((string seen, string sha256) in files)
            {
                if (string.Equals(Normal(seen), wanted, StringComparison.OrdinalIgnoreCase))
                {
                    return sha256;
                }
            }
        }

        return string.Empty;
    }

    /// <summary>The files a receipt saw, each with the sha256 it saw it at: a read's file, an excerpt's, a write's or edit's result.</summary>
    private static IReadOnlyList<(string Path, string Sha256)> Files(string kind, ToolReceipt receipt)
    {
        if (kind is Write or Edit)
        {
            return receipt.Target is { After: { } after } target ? [(target.Path, Convert.ToHexStringLower(after.ToArray()))] : [];
        }

        JsonElement data = receipt.Data;
        if (data.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        if (string.Equals(kind, Read, StringComparison.Ordinal))
        {
            return data.TryGetProperty("path", out JsonElement path) && data.TryGetProperty("sha256", out JsonElement sha) && path.ValueKind == JsonValueKind.String && sha.ValueKind == JsonValueKind.String
                ? [(path.GetString()!, sha.GetString()!)]
                : [];
        }

        return data.TryGetProperty("excerpts", out JsonElement excerpts) && excerpts.ValueKind == JsonValueKind.Array
            ? [.. excerpts.EnumerateArray()
                .Select(static excerpt => excerpt.TryGetProperty("file", out JsonElement file) && file.ValueKind == JsonValueKind.String ? KernelTools.FileReference(file.GetString()!) : null)
                .OfType<(string Path, string Sha256)>()]
            : [];
    }

    /// <summary>A workspace path as compared: forward slashes, no leading <c>./</c>.</summary>
    private static string Normal(string path)
    {
        string forward = path.Replace('\\', '/');
        while (forward.StartsWith("./", StringComparison.Ordinal))
        {
            forward = forward[2..];
        }

        return forward;
    }

    /// <summary>The arguments as JSON text, with the receipt-backed precondition replacing any model-supplied value.</summary>
    private static string With(JsonElement arguments, string expected)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (JsonProperty member in arguments.EnumerateObject())
            {
                if (!string.Equals(member.Name, Argument, StringComparison.Ordinal))
                {
                    member.WriteTo(writer);
                }
            }

            writer.WriteString(Argument, expected);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
