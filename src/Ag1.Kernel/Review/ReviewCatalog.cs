using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Review;

/// <summary>
/// The tools of a reviewer (2026-12-10): its session's <c>read</c>, <c>grep</c>, <c>find</c>, <c>ls</c> and <c>shell</c>, which its
/// turn runs in the read-only tier, and <c>verdict</c>, which no session's catalog holds. A call of any other tool is refused as unknown
/// before anything runs. The catalog carries the desk that answers the reviewer's verdicts.
/// </summary>
internal sealed class ReviewCatalog : IToolCatalog
{
    /// <summary>The tools of the session's catalog a reviewer is offered, in this order.</summary>
    public static IReadOnlyList<string> Reading { get; } = ["read", "grep", "find", "ls", "shell"];

    private readonly IToolCatalog _inner;
    private readonly IToolCatalog _verdicts;

    /// <summary>The reading tools of <paramref name="inner"/> and the verdict of <paramref name="verdicts"/>, answered at <paramref name="desk"/>.</summary>
    public ReviewCatalog(IToolCatalog inner, IToolCatalog verdicts, VerdictDesk desk)
    {
        _inner = inner;
        _verdicts = verdicts;
        Desk = desk;
        Entries = [.. Reading.SelectMany(name => inner.Entries.Where(entry => string.Equals(entry.Name, name, StringComparison.Ordinal))), .. verdicts.Entries];
    }

    /// <summary>Where the reviewer's verdicts are answered.</summary>
    public VerdictDesk Desk { get; }

    public IReadOnlyList<ToolCatalogEntry> Entries { get; }

    /// <summary>The desk of the review <paramref name="scope"/> runs in.</summary>
    /// <exception cref="ToolException">The scope is not a reviewer's.</exception>
    public static VerdictDesk DeskOf(ExecutionScope scope) =>
        scope.Ports.Catalog is ReviewCatalog review ? review.Desk : throw new ToolException(ErrorCodes.ToolUnknown, "verdict is offered only to a reviewer; nothing was recorded.");

    public bool TryPrepare(string tool, JsonElement arguments, [NotNullWhen(true)] out PreparedToolCall? call, [NotNullWhen(false)] out ToolFailure? failure)
    {
        if (string.Equals(tool, KernelTools.Verdict, StringComparison.Ordinal))
        {
            return _verdicts.TryPrepare(tool, arguments, out call, out failure);
        }

        if (!Reading.Contains(tool, StringComparer.Ordinal))
        {
            call = null;
            failure = new ToolFailure(ErrorCodes.ToolUnknown.Value, ErrorCodes.ToolUnknown.Class, $"'{tool}' is not a tool of this review. Its tools are: {string.Join(", ", Entries.Select(static entry => entry.Name))}; the workspace is read-only to it.");
            return false;
        }

        return _inner.TryPrepare(tool, arguments, out call, out failure);
    }

    public IToolCatalog ForWorkspace(string workspaceRoot) => new ReviewCatalog(_inner.ForWorkspace(workspaceRoot), _verdicts, Desk);

    public Sha256Digest? CommandDigest(PreparedToolCall call, ToolHostEnvironment environment) => Of(call.Entry.Name).CommandDigest(call, environment);

    public IReadOnlyList<ApprovalField> Describe(PreparedToolCall call, ToolHostEnvironment environment, string? preview) => Of(call.Entry.Name).Describe(call, environment, preview);

    public string Render(ToolReceipt receipt, Sha256Digest resultDigest) => Of(receipt.Tool).Render(receipt, resultDigest);

    public ResultSource? SourceOf(ToolReceipt receipt) => Of(receipt.Tool).SourceOf(receipt);

    public IReadOnlyList<WebPageSource> WebSourcesOf(ToolReceipt receipt) => Of(receipt.Tool).WebSourcesOf(receipt);

    private IToolCatalog Of(string tool) => string.Equals(tool, KernelTools.Verdict, StringComparison.Ordinal) ? _verdicts : _inner;
}
