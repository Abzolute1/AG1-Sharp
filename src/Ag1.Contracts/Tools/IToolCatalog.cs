using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Ag1.Domain.Authority;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;

namespace Ag1.Contracts.Tools;

/// <summary>
/// The tools a build knows, and everything about them that depends on which tool it is: checking arguments,
/// describing a call to an approver and showing a receipt to the model. The kernel knows tools only through
/// this interface and the data of <see cref="ToolCatalogEntry"/>.
/// </summary>
public interface IToolCatalog
{
    /// <summary>Every tool, in a fixed order.</summary>
    IReadOnlyList<ToolCatalogEntry> Entries { get; }

    /// <summary>
    /// This catalog for the sessions of the workspace whose granted root is <paramref name="workspaceRoot"/> (audit 2026-12-02,
    /// T8): it may also accept a path argument that names a place below that root by its absolute path, as the path below
    /// it. Its <see cref="Entries"/> are this catalog's, the same for every root, so what a model is offered never names a
    /// root. A catalog that forgives no path is its own.
    /// </summary>
    IToolCatalog ForWorkspace(string workspaceRoot) => this;

    /// <summary>
    /// Checks the model's arguments against the tool's schema. A failure is a typed error for the model; no
    /// operation exists for a call that fails here.
    /// </summary>
    bool TryPrepare(
        string tool,
        JsonElement arguments,
        [NotNullWhen(true)] out PreparedToolCall? call,
        [NotNullWhen(false)] out ToolFailure? failure);

    /// <summary>
    /// The digest of exactly what the call starts, for a tool that starts a process (plan revision 29); null for every
    /// other tool. The action digest binds it, and the tool host starts nothing with another one.
    /// </summary>
    Sha256Digest? CommandDigest(PreparedToolCall call, ToolHostEnvironment environment);

    /// <summary>
    /// The complete action as labelled values for an approver (design spec §7.10).
    /// <paramref name="preview"/> is the full diff of a file change, when the tool makes one.
    /// </summary>
    [DisplayOnly]
    IReadOnlyList<ApprovalField> Describe(PreparedToolCall call, ToolHostEnvironment environment, string? preview);

    /// <summary>
    /// What the model is shown for a receipt: text within the tool's result budget. What does not fit is
    /// referred to by <paramref name="resultDigest"/>, under which the whole receipt is stored.
    /// </summary>
    string Render(ToolReceipt receipt, Sha256Digest resultDigest);

    /// <summary>The file a receipt's result shows lines of; null for a result that is not the content of one file.</summary>
    ResultSource? SourceOf(ToolReceipt receipt);

    /// <summary>The web pages a receipt's call drew on, for display (plan revision 76, C21); none for a tool that reads no web.</summary>
    IReadOnlyList<WebPageSource> WebSourcesOf(ToolReceipt receipt) => [];

    /// <summary>
    /// What a receipt that succeeded amounts to when it is not simply complete (plan revision 77, C22): it found nothing
    /// (<c>notice</c>), or it could not do what it was asked (<c>unavailable</c>); null when it is complete.
    /// </summary>
    ToolLevel? LevelOf(ToolReceipt receipt) => null;
}
