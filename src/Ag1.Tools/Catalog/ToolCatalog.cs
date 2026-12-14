using System.Buffers;
using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The tools of this build (design spec P3.4 contract 8): <c>read</c>, <c>ls</c>, <c>grep</c>, <c>find</c>,
/// <c>write</c>, <c>edit</c> and <c>shell</c>. Immutable once created.
/// </summary>
public sealed class ToolCatalog : IToolCatalog
{
    private const string PreviewMember = "preview";

    private readonly FrozenDictionary<string, ToolSpec> _specs;
    private readonly string? _workspaceRoot;

    private ToolCatalog(IReadOnlyList<ToolSpec> specs)
    {
        _specs = specs.ToFrozenDictionary(static spec => spec.Entry.Name, StringComparer.Ordinal);
        Entries = [.. specs.Select(static spec => spec.Entry)];
    }

    private ToolCatalog(ToolCatalog tools, string workspaceRoot)
    {
        _specs = tools._specs;
        Entries = tools.Entries;
        _workspaceRoot = workspaceRoot;
    }

    /// <inheritdoc />
    public IReadOnlyList<ToolCatalogEntry> Entries { get; }

    /// <summary>
    /// The default catalog: the tools of P3 and P4, the two web tools of plan revision 76 (C21), the two MCP tools of plan revision 112 (C11),
    /// github (revision 114) and preview (P9.0, revision 167).
    /// </summary>
    public static ToolCatalog CreateDefault() =>
        Create([new ReadSpec(), new LsSpec(), new GrepSpec(), new FindSpec(), new WriteSpec(), new EditSpec(), new ShellSpec(), new TaskStateSpec(), new TodoSpec(), new ArtifactSpec(), new MemorySpec(), new EpisodeSpec(), new SourceContextSpec(), new RepoSpec(), new JobSpec(), new TaskSpec(), new CheckSpec(), new SubmitPlanSpec(), new CompleteSpec(), new SubmitSummarySpec(), new WebSearchSpec(), new WebFetchSpec(), new WebDownloadSpec(), new McpSearchSpec(), new McpCallSpec(), new GitHubSpec(), new PreviewSpec(), new MockupSpec()]);

    /// <summary>
    /// The independent review's own tool, <c>verdict</c> (2026-12-10), alone: a reviewer is offered it beside the reading tools of its
    /// session's catalog, and no session's catalog holds it.
    /// </summary>
    public static ToolCatalog CreateVerdict() => Create([new VerdictSpec()]);

    /// <summary>
    /// This catalog for the session of one workspace (audit T8): it also forgives an absolute path that lies below
    /// <paramref name="workspaceRoot"/>, the full path of the granted root, as <see cref="ForgivenPaths"/> describes.
    /// Every caller that prepares a session's calls must use the same one, so a call prepares alike every time.
    /// </summary>
    public ToolCatalog ForWorkspace(string workspaceRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceRoot);
        return new ToolCatalog(this, workspaceRoot);
    }

    /// <inheritdoc />
    IToolCatalog IToolCatalog.ForWorkspace(string workspaceRoot) => ForWorkspace(workspaceRoot);

    /// <inheritdoc />
    public bool TryPrepare(string tool, JsonElement arguments, [NotNullWhen(true)] out PreparedToolCall? call, [NotNullWhen(false)] out ToolFailure? failure)
    {
        call = null;
        failure = null;
        if (!_specs.TryGetValue(tool, out ToolSpec? spec))
        {
            failure = Fail(ErrorCodes.ToolUnknown, $"'{Printable(tool)}' is not a tool. The tools are: {string.Join(", ", Entries.Select(static entry => entry.Name))}.");
            return false;
        }

        // A path in a form models write but the textual rules refuse is forgiven first (C20); the rules judge the result.
        using JsonDocument? forgiven = spec.ForgivenPath is { } path ? ForgivenPaths.Apply(arguments, path.Name, path.Optional, _workspaceRoot) : null;
        arguments = forgiven?.RootElement ?? arguments;
        using JsonDocument? normalized = spec.Normalize(arguments);
        arguments = normalized?.RootElement ?? arguments;

        // A number or a boolean written as a string ("start":"91") is taken where the schema can read it only one way (2026-12-10).
        using JsonDocument? coerced = spec.Schema.Coerce(arguments);
        arguments = coerced?.RootElement ?? arguments;
        if ((spec.Schema.Validate(arguments) ?? spec.Check(arguments)) is { } problem)
        {
            failure = Fail(ErrorCodes.ToolArgumentsInvalid, $"The arguments of '{tool}' are not valid: {problem}.");
            return false;
        }

        try
        {
            byte[] canonical = CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(arguments.GetRawText()));
            // A null array converts to an empty memory, not to no preview, so the absent case is never an array.
            ReadOnlyMemory<byte>? preview = null;
            if (spec.HasPreview)
            {
                preview = WithPreview(arguments);
            }

            IReadOnlyList<string>? origins = spec.Entry.Egress ? spec.Origins(arguments) ?? [] : null;
            call = new PreparedToolCall(spec.Entry, canonical, preview, spec.TimeoutMs(arguments), RuleArguments(spec, arguments), origins)
            {
                DurableState = spec.DurableStateOf(arguments),
            };
            return true;
        }
        catch (CanonicalJsonException unusable)
        {
            failure = Fail(ErrorCodes.ToolArgumentsInvalid, $"The arguments of '{tool}' cannot be used: {unusable.Message}");
            return false;
        }
    }

    /// <inheritdoc />
    public Sha256Digest? CommandDigest(PreparedToolCall call, ToolHostEnvironment environment)
    {
        using JsonDocument arguments = JsonDocument.Parse(call.ArgsCanonical);
        return SpecOf(call.Entry.Name).Command(arguments.RootElement, environment)?.Digest;
    }

    /// <inheritdoc />
    public IReadOnlyList<ApprovalField> Describe(PreparedToolCall call, ToolHostEnvironment environment, string? preview)
    {
        using JsonDocument arguments = JsonDocument.Parse(call.ArgsCanonical);
        return SpecOf(call.Entry.Name).Describe(arguments.RootElement, environment, preview);
    }

    /// <inheritdoc />
    public string Render(ToolReceipt receipt, Sha256Digest resultDigest)
    {
        // gitwire's receipt is the result of a github call that took in a fetch (GitHub stage 2), said as github's are.
        if (!_specs.TryGetValue(string.Equals(receipt.Tool, ToolNames.GitWire, StringComparison.Ordinal) ? ToolNames.GitHub : receipt.Tool, out ToolSpec? spec))
        {
            // A receipt of a tool this build no longer has: shown as recorded.
            return ResultText.Fit(receipt.Error is { } unknown ? ErrorLine(unknown) : receipt.Data.GetRawText(), ToolLimits.ResultBytes, resultDigest);
        }

        string text = receipt.Error is { } error
            ? (spec.PlainFailures ? $"error: {error.Message}\n" : ErrorLine(error)) + NextStep(spec, error) + spec.RenderFailureDetail(receipt)
            : spec.Render(receipt);
        return ResultText.Fit(text, spec.Entry.ResultBudgetBytes, resultDigest);
    }

    /// <inheritdoc />
    public ToolLevel? LevelOf(ToolReceipt receipt) =>
        receipt.Error is null && _specs.TryGetValue(receipt.Tool, out ToolSpec? spec) ? spec.Level(receipt) : null;

    /// <inheritdoc />
    public IReadOnlyList<WebPageSource> WebSourcesOf(ToolReceipt receipt) =>
        receipt.Error is null && _specs.TryGetValue(receipt.Tool, out ToolSpec? spec) ? spec.WebSources(receipt) : [];

    /// <inheritdoc />
    public ResultSource? SourceOf(ToolReceipt receipt) =>
        receipt.Error is null && _specs.TryGetValue(receipt.Tool, out ToolSpec? spec) ? spec.Source(receipt) : null;

    /// <summary>Creates a catalog from specs, each of which must pass the registration rules.</summary>
    /// <exception cref="ToolException"><see cref="ErrorCodes.ToolCatalogInvalid"/>: an entry breaks a rule or two tools share a name.</exception>
    internal static ToolCatalog Create(IReadOnlyList<ToolSpec> specs)
    {
        foreach (ToolSpec spec in specs)
        {
            CatalogRules.Require(spec.Entry, spec.Schema);
        }

        if (specs.Select(static spec => spec.Entry.Name).Distinct(StringComparer.Ordinal).Count() != specs.Count)
        {
            throw new ToolException(ErrorCodes.ToolCatalogInvalid, "Two tools cannot be registered under one name.");
        }

        return new ToolCatalog(specs);
    }

    /// <summary>
    /// What to do after a path failed (plan revision 76, C20): a line that names the tool to use next, for the file tools'
    /// failures a model can act on; empty for the rest.
    /// </summary>
    internal static string NextStep(ToolSpec spec, ToolFailure error)
    {
        if (spec.ForgivenPath is not { } path)
        {
            return string.Empty;
        }

        bool wantsFolder = path.Optional;
        if (string.Equals(error.Code, ErrorCodes.PathNotFound.Value, StringComparison.Ordinal))
        {
            return "Next: use ls on its folder, or find to locate it, before trying again.\n";
        }

        if (string.Equals(error.Code, ErrorCodes.PathWrongKind.Value, StringComparison.Ordinal))
        {
            return wantsFolder ? "Next: that is a file; use read for a file, or give its folder as path.\n" : "Next: that is a folder; use ls to list it, then read one of its files.\n";
        }

        return string.Empty;
    }

    /// <summary>The line that opens every failed result: the error's class, its stable code and what happened.</summary>
    private static string ErrorLine(ToolFailure error) => $"error: {error.Class} ({error.Code}): {error.Message}\n";

    private static ToolFailure Fail(ErrorCode code, string message) => new(code.Value, code.Class, message);

    /// <summary>A name the model made up, cut and with nothing in it that could change how a message reads.</summary>
    private static string Printable(string name) =>
        string.Concat(name.Take(64).Select(static c => char.IsControl(c) || c == '\'' ? '?' : c));

    private static byte[] WithPreview(JsonElement arguments)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            // The dry run's own members are the harness's alone (2026-12-11): any the arguments carry are left out, never repeated.
            foreach (JsonProperty member in arguments.EnumerateObject().Where(static member => member.Name is not (PreviewMember or "previewedSha256")))
            {
                member.WriteTo(writer);
            }

            writer.WriteBoolean(PreviewMember, value: true);
            writer.WriteEndObject();
        }

        return CanonicalJson.Canonicalize(buffer.WrittenSpan);
    }

    private static Dictionary<string, string> RuleArguments(ToolSpec spec, JsonElement arguments)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string name in spec.Entry.RuleArguments)
        {
            if (arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
            {
                values[name] = value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
            }
            else if (!arguments.TryGetProperty(name, out _) && spec.RuleDefault(name) is { } usual)
            {
                values[name] = usual;
            }
        }

        return values;
    }

    private ToolSpec SpecOf(string tool) =>
        _specs.TryGetValue(tool, out ToolSpec? spec) ? spec : throw new ToolException(ErrorCodes.ToolUnknown, $"'{Printable(tool)}' is not a tool of this catalog.");
}
