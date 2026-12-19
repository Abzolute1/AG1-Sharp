using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Working;

namespace Ag1.Kernel.Context;

/// <summary>The stable system prompt, visible tools and project instructions. Replaced together when tool visibility changes.</summary>
internal sealed class ContextHead
{
    private readonly byte[] _encodedTools;
    private readonly string? _instructions;
    private readonly Sha256Digest? _instructionsDigest;
    private readonly IReadOnlyList<ToolDefinition> _tools;
    private readonly InstructionsRecord? _instructionsPart;

    /// <summary>The first request for an explicit picture offers no workspace tools. A native renderer needs no function schema.</summary>
    public static ContextHead ForImage(IToolCatalog catalog, KernelOptions options, ImageTool images, bool uploaded)
    {
        bool native = images.NativeFor(options.Provider);
        bool show = uploaded || native || images.LocalPreviewFor(options.Provider);
        int pixels = show && images.Source is { } source ? ImageCost.Tokens(ImageCost.WireOf(options.Provider), source) : 0;
        // Native image_generation, tool_choice and parallel_tool_calls together take under 200 characters.
        int instructions = native ? 200 : ImageTool.LocalInstructions(images.Source is not null).Length;
        // An upload already appears in the user's message. A previous result is a live reference only.
        int extra = instructions + (uploaded ? 0 : pixels * ContextBudget.UnitsPerToken);
        var hidden = catalog.Entries.Select(static entry => entry.Name).ToHashSet(StringComparer.Ordinal);
        var head = new ContextHead(catalog, options, hidden, native ? null : ImageTool.LocalFunction)
        {
            ExtraUnits = extra,
            ImageAllowance = pixels + ((instructions + ContextBudget.UnitsPerToken - 1) / ContextBudget.UnitsPerToken),
        };
        head.Parts[1] += extra;
        return head;
    }

    /// <summary>Temporary wire costs. No picture, prompt or live grant is retained in the head.</summary>
    public int ExtraUnits { get; private init; }
    public int? ImageAllowance { get; private init; }

    public ContextHead(IToolCatalog catalog, KernelOptions options, IReadOnlySet<string> hidden, ToolDefinition? image = null)
    {
        _instructions = options.Instructions?.Framed();
        _instructionsDigest = _instructions is null ? null : ModelCodec.SystemDigest(_instructions);
        _instructionsPart = options.Instructions is { } instructions && _instructionsDigest is { } digest
            ? new InstructionsRecord(instructions.File, digest, instructions.Bytes, instructions.Cut)
            : null;
        Hidden = hidden;
        ToolCatalogEntry[] visible = [.. catalog.Entries.Where(entry => !Hidden.Contains(entry.Name))];
        _tools = image is null ? [.. visible.Select(static entry => entry.ToDefinition())] : [image];
        _encodedTools = ModelCodec.EncodeTools(_tools);

        // Keep wording stable across turns. Real provider counts can raise the calibration
        // after the first request. Allow 25% drift when selecting wording so a plain chat
        // near the half-window guard does not suddenly stop during a long read.
        int window = options.Context.WindowTokens;
        int usable = WorkingModes.Usable(window, WorkingMemory.FloorOf(options.MaxOutputTokens), WorkingMemory.DefaultMargin(window));
        int units = SystemPrompt.Text.Length + Encoding.UTF8.GetCharCount(_encodedTools) + (_instructions?.Length ?? 0);
        long estimated = (units + (long)ContextBudget.UnitsPerToken - 1) / ContextBudget.UnitsPerToken;
        long protectedHead = options.CalibrateTokens ? (estimated * 5 + 3) / 4 : estimated;
        if (image is null && protectedHead * 2 > usable)
        {
            _tools = [.. visible.Select(static entry => entry.CompactDescription is { } brief && brief.Length < entry.Description.Length
                ? new ToolDefinition(entry.Name, brief, entry.InputSchema)
                : entry.ToDefinition())];
            _encodedTools = ModelCodec.EncodeTools(_tools);
        }

        ToolSurface = Sha256Digest.Compute(_encodedTools);
        Bytes = Encoding.UTF8.GetByteCount(SystemPrompt.Text) + _encodedTools.Length + (_instructions is null ? 0 : Encoding.UTF8.GetByteCount(_instructions));
        Units = SystemPrompt.Text.Length + Encoding.UTF8.GetCharCount(_encodedTools) + (_instructions?.Length ?? 0);
        Parts = ContextParts.Head(_tools, _encodedTools, _instructions?.Length ?? 0);
    }

    public IReadOnlySet<string> Hidden { get; }
    public Sha256Digest ToolSurface { get; }
    public int Bytes { get; }
    public int Units { get; }
    public long[] Parts { get; }

    public Sha256Digest RequestDigest(ModelEffort effort, int limit, int count, Sha256Digest messages) =>
        Sha256Digest.Compute(ModelCodec.EncodeSummary(effort, limit, count, messages, SystemPrompt.Digest, ToolSurface, _instructionsDigest));

    public RequestParts PartsFor(CompileResult result, Sha256Digest tail, int limit, ModelEffort effort) =>
        new(SystemPrompt.Digest, ToolSurface, tail, limit, effort, MarkersOf(result), _instructionsPart);

    public ModelRequest Request(ModelMessage[] messages, int limit, ModelEffort effort) =>
        new(SystemPrompt.Text, messages, _tools, limit, effort, _instructions);

    /// <summary>The head's stored parts: the system prompt, the tool definitions, and the project's instructions when there are any.</summary>
    public void Record(PendingRecords pending)
    {
        pending.Add(SystemPrompt.Digest, Encoding.UTF8.GetBytes(SystemPrompt.Text));
        pending.Add(ToolSurface, _encodedTools);
        if (_instructions is not null && _instructionsDigest is { } digest)
        {
            pending.Add(digest, Encoding.UTF8.GetBytes(_instructions));
        }
    }

    private static MarkerRecord[] MarkersOf(CompileResult result)
    {
        MarkerRecord[] markers = [.. result.Markers.Select(static marker => new MarkerRecord(marker.Kind, marker.BeforeSeq, marker.Form.Encoded.Digest, marker.State))];
        if (result.SkillsKept is { } skills)
        {
            // PassResult places this message immediately after the final custody or summary marker.
            int index = Array.FindLastIndex(markers, static marker => marker.Kind is MarkerKind.Custody or MarkerKind.Summary);
            markers[index] = markers[index] with { KeptSkills = Projected.Encode(skills).Digest };
        }

        return markers;
    }
}
