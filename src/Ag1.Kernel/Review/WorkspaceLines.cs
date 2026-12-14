using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ag1.Contracts.Tools;
using Ag1.Domain.Canonical;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Review;

/// <summary>
/// The lines of workspace files as they stand now, for the check of a verdict's quotes (2026-12-10): each window is one contained read-only
/// <c>read</c> of the reviewer's session, on its record as <see cref="KernelTools.VerdictReadKind"/>, and read once per verdict call.
/// </summary>
internal sealed partial class WorkspaceLines
{
    /// <summary>The most windows one verdict call reads: a finding and a checked entry cite at most two files each.</summary>
    public const int MostReads = 160;

    private readonly ExecutionScope _scope;
    private readonly string _callId;
    private readonly Dictionary<(string Path, int First, int Count), (IReadOnlyList<string> Lines, string? Problem)> _read = [];

    public WorkspaceLines(ExecutionScope scope, string callId)
    {
        _scope = scope;
        _callId = callId;
    }

    /// <summary>
    /// Lines <paramref name="first"/> to <paramref name="first"/> + <paramref name="count"/> - 1 of <paramref name="path"/>, as many as the
    /// file has, joined by line feeds; or why they could not be read.
    /// </summary>
    public async Task<(string Text, string? Problem)> WindowAsync(string path, int first, int count, CancellationToken cancellationToken)
    {
        if (!_read.TryGetValue((path, first, count), out (IReadOnlyList<string> Lines, string? Problem) window))
        {
            window = _read.Count >= MostReads ? ([], "this verdict cites more places than are checked in one call") : await ReadAsync(path, first, count, cancellationToken).ConfigureAwait(false);
            _read[(path, first, count)] = window;
        }

        return (string.Join('\n', window.Lines), window.Problem);
    }

    private async Task<(IReadOnlyList<string> Lines, string? Problem)> ReadAsync(string path, int first, int count, CancellationToken cancellationToken)
    {
        ToolCatalogEntry entry = _scope.Ports.Catalog.Entries.First(static candidate => string.Equals(candidate.Name, "read", StringComparison.Ordinal));
        JsonElement asked = CognitionJson.Build(writer =>
        {
            writer.WriteString("path", path);
            writer.WriteNumber("offset", first);
            writer.WriteNumber("limit", count);
        });
        byte[] arguments = CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(asked.GetRawText()));
        var request = new OperationRequest(
            KernelTools.VerdictReadKind,
            entry,
            string.Create(CultureInfo.InvariantCulture, $"{_callId}:read:{_read.Count + 1}"),
            arguments,
            ToolEffect.Read,
            ContainmentTier.ReadOnly,
            MutatesWorkspace: false,
            entry.TimeoutMsDefault,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["path"] = path },
            Target: null,
            Describe: static () => [])
        {
            ToolHostTool = "read",
        };
        OperationRecord read = await new OperationExecutor(_scope).RunAsync(request, cancellationToken).ConfigureAwait(false);
        if (read.ResultDigest is not { } digest)
        {
            return ([], $"the file could not be read ({read.State}{(read.Reason is { } reason ? ": " + reason : string.Empty)})");
        }

        ToolReceipt receipt = await ReceiptStore.LoadAsync(_scope.Ports.Blobs, digest, cancellationToken).ConfigureAwait(false);
        if (read.State != OperationState.Succeeded || receipt.Error is not null)
        {
            return ([], "the file could not be read: " + (receipt.Error?.Message ?? read.State.ToString()));
        }

        // read numbers its lines as "     12\tthe line"; the window is the lines whose numbers fall in it.
        string text = receipt.Data.TryGetProperty("text", out JsonElement lines) && lines.ValueKind == JsonValueKind.String ? lines.GetString()! : string.Empty;
        return ([.. Numbered().Matches(text)
            .Where(match => int.Parse(match.Groups["number"].ValueSpan, CultureInfo.InvariantCulture) is var number && number >= first && number < first + count)
            .Select(static match => match.Groups["line"].Value.TrimEnd('\r'))], null);
    }

    [GeneratedRegex(@"^ *(?<number>\d+)\t(?<line>.*)$", RegexOptions.Multiline | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Numbered();
}
