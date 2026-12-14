using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Execution;

/// <summary>What the model is told about one tool call.</summary>
/// <param name="Source">Where the content comes from: <c>tool:&lt;name&gt;</c> for a receipt, <c>harness</c> for the kernel's own words.</param>
/// <param name="OperationId">The operation the call became, when it became one.</param>
/// <param name="Content">The text, not yet inside its envelope.</param>
/// <param name="IsError">Whether the call failed.</param>
internal sealed record ToolResult(string Source, OperationId? OperationId, string Content, bool IsError)
{
    /// <summary>The result budget of a call that has no tool of its own.</summary>
    public const int DefaultBudgetBytes = 24 * 1024;

    /// <summary>The tool the result belongs to; <c>harness</c> when the kernel itself answered.</summary>
    public string Tool { get; init; } = Context.Envelope.HarnessSource;

    /// <summary>The most bytes of this result that stay in view before it is stored and referred to.</summary>
    public int BudgetBytes { get; init; } = DefaultBudgetBytes;

    /// <summary>The stored receipt the content was rendered from; null for the kernel's own words.</summary>
    public Sha256Digest? Receipt { get; init; }

    /// <summary>The file the content shows lines of, when it does.</summary>
    public ResultSource? File { get; init; }

    /// <summary>The web pages the call drew on, for display (plan revision 76, C21).</summary>
    public IReadOnlyList<WebPageSource> WebSources { get; init; } = [];

    /// <summary>The pictures the call returned, by reference, which its result carries to a model (plan revision 183, row D-P8-106).</summary>
    public IReadOnlyList<Contracts.Model.ImagePart> Images { get; init; } = [];
}
