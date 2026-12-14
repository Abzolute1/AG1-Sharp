using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// The tool catalog of a later build whose renderers were changed on purpose (design spec AC-4.29): the
/// same tools with the same definitions, but every receipt is shown in another format, cut much shorter, and
/// a file is named differently. Whatever this build renders differs from what the build before it rendered
/// for the same receipt.
/// </summary>
internal sealed class MutatedCatalog(IToolCatalog inner) : IToolCatalog
{
    /// <summary>What every result this build renders begins with.</summary>
    public const string Sign = "RESULT, AS A LATER BUILD SHOWS IT";

    private const int Kept = 300;

    public IReadOnlyList<ToolCatalogEntry> Entries => inner.Entries;

    public bool TryPrepare(string tool, JsonElement arguments, [NotNullWhen(true)] out PreparedToolCall? call, [NotNullWhen(false)] out ToolFailure? failure) =>
        inner.TryPrepare(tool, arguments, out call, out failure);

    public Sha256Digest? CommandDigest(PreparedToolCall call, ToolHostEnvironment environment) => inner.CommandDigest(call, environment);

    public IReadOnlyList<ApprovalField> Describe(PreparedToolCall call, ToolHostEnvironment environment, string? preview) => inner.Describe(call, environment, preview);

    public string Render(ToolReceipt receipt, Sha256Digest resultDigest)
    {
        string usual = inner.Render(receipt, resultDigest);
        return $"{Sign}\n{usual[..Math.Min(usual.Length, Kept)].ToUpperInvariant()}\n[the rest was cut]\n";
    }

    public ResultSource? SourceOf(ToolReceipt receipt) =>
        inner.SourceOf(receipt) is { } source ? source with { Path = "elsewhere/" + source.Path, FirstLine = source.FirstLine + 1 } : null;
}
