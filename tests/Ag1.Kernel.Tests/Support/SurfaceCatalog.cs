using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// The default catalog with only some of its tools offered. A test whose context window is calibrated against the
/// size of the request's head uses the seven tools of P3, so that a tool added by a later step changes neither the
/// head nor what the test measures.
/// </summary>
internal sealed class SurfaceCatalog(IToolCatalog inner, IReadOnlyCollection<string> offered) : IToolCatalog
{
    /// <summary>The seven tools of P3: the head the calibrated windows were measured with.</summary>
    public static readonly string[] P3 = ["read", "ls", "grep", "find", "write", "edit", "shell"];

    public IReadOnlyList<ToolCatalogEntry> Entries { get; } = [.. inner.Entries.Where(entry => offered.Contains(entry.Name, StringComparer.Ordinal))];

    /// <summary>The default catalog with P3's tools only.</summary>
    public static SurfaceCatalog OfP3() => new(Tools.Catalog.ToolCatalog.CreateDefault(), P3);

    public bool TryPrepare(string tool, JsonElement arguments, [NotNullWhen(true)] out PreparedToolCall? call, [NotNullWhen(false)] out ToolFailure? failure) =>
        offered.Contains(tool, StringComparer.Ordinal)
            ? inner.TryPrepare(tool, arguments, out call, out failure)
            : inner.TryPrepare("\u0000not offered", arguments, out call, out failure);

    public Sha256Digest? CommandDigest(PreparedToolCall call, ToolHostEnvironment environment) => inner.CommandDigest(call, environment);

    public IReadOnlyList<ApprovalField> Describe(PreparedToolCall call, ToolHostEnvironment environment, string? preview) => inner.Describe(call, environment, preview);

    public string Render(ToolReceipt receipt, Sha256Digest resultDigest) => inner.Render(receipt, resultDigest);

    public ResultSource? SourceOf(ToolReceipt receipt) => inner.SourceOf(receipt);
}
