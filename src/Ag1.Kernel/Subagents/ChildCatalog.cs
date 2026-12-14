using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;

namespace Ag1.Kernel.Subagents;

/// <summary>
/// The tools of a child's profile (plan revision 52, T3): the catalog it is given, narrowed, so that a call of any
/// other tool, <c>task</c> included, is refused as unknown before anything runs. An implement child's <c>write</c> and
/// <c>edit</c> of a path outside its claims is refused the same way, before anything runs (parallel subagents of 2026-12-03);
/// a checker reads and runs the verifiers, and changes no file itself.
/// </summary>
internal sealed class ChildCatalog : IToolCatalog
{
    private static readonly string[] Explore = ["read", "ls", "grep", "find", "repo", "shell", "artifact"];
    private static readonly string[] Implement = ["read", "ls", "grep", "find", "write", "edit", "shell", "check", "artifact"];
    private static readonly string[] Checker = ["read", "ls", "grep", "find", "repo", "check", "artifact"];
    private static readonly string[] Writes = ["write", "edit"];

    private readonly IToolCatalog _inner;
    private readonly HashSet<string> _allowed;
    private readonly ChildClaims _claims;

    private ChildCatalog(IToolCatalog inner, IEnumerable<string> allowed, ChildClaims claims)
    {
        _inner = inner;
        _allowed = new HashSet<string>(allowed, StringComparer.Ordinal);
        _claims = claims;
        Entries = [.. inner.Entries.Where(entry => _allowed.Contains(entry.Name))];
    }

    public IReadOnlyList<ToolCatalogEntry> Entries { get; }

    public static ChildCatalog For(IToolCatalog inner, SubagentProfile profile) => For(inner, profile, ChildClaims.Whole, checker: false);

    /// <summary>The catalog of a child of <paramref name="profile"/> that may write <paramref name="claims"/>; a checker's when <paramref name="checker"/>.</summary>
    public static ChildCatalog For(IToolCatalog inner, SubagentProfile profile, ChildClaims claims, bool checker) =>
        new(inner, checker ? Checker : profile == SubagentProfile.Implement ? Implement : Explore, claims);

    public bool TryPrepare(string tool, JsonElement arguments, [NotNullWhen(true)] out PreparedToolCall? call, [NotNullWhen(false)] out ToolFailure? failure)
    {
        if (!_allowed.Contains(tool))
        {
            call = null;
            failure = new ToolFailure(ErrorCodes.ToolUnknown.Value, ErrorCodes.ToolUnknown.Class, $"'{tool}' is not a tool of this subagent. Its tools are: {string.Join(", ", Entries.Select(static entry => entry.Name))}.");
            return false;
        }

        if (!_inner.TryPrepare(tool, arguments, out call, out failure))
        {
            return false;
        }

        // The claims judge the path the call will write, as the catalog forgave it (2026-12-10): ./src/a.cs is src/a.cs.
        if (Writes.Contains(tool, StringComparer.Ordinal) && PathOf(call) is var path && !_claims.Covers(path))
        {
            // Another subagent may be writing there now: the claims are what keeps two of them off the same file.
            call = null;
            failure = new ToolFailure(ErrorCodes.SubagentClaimRefused.Value, ErrorCodes.SubagentClaimRefused.Class, $"'{path}' is outside what this subagent claimed ({_claims}), so nothing was written. Change only those files, or say in your answer what else needs changing.");
            return false;
        }

        return true;
    }

    public IToolCatalog ForWorkspace(string workspaceRoot) => new ChildCatalog(_inner.ForWorkspace(workspaceRoot), _allowed, _claims);

    public Sha256Digest? CommandDigest(PreparedToolCall call, ToolHostEnvironment environment) => _inner.CommandDigest(call, environment);

    public IReadOnlyList<ApprovalField> Describe(PreparedToolCall call, ToolHostEnvironment environment, string? preview) => _inner.Describe(call, environment, preview);

    public string Render(ToolReceipt receipt, Sha256Digest resultDigest) => _inner.Render(receipt, resultDigest);

    public ResultSource? SourceOf(ToolReceipt receipt) => _inner.SourceOf(receipt);

    public IReadOnlyList<WebPageSource> WebSourcesOf(ToolReceipt receipt) => _inner.WebSourcesOf(receipt);

    private static string? PathOf(PreparedToolCall call)
    {
        using JsonDocument arguments = JsonDocument.Parse(call.ArgsCanonical);
        return arguments.RootElement.TryGetProperty("path", out JsonElement path) && path.ValueKind == JsonValueKind.String ? path.GetString() : null;
    }
}
