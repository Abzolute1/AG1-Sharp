using System.Text;
using Ag1.Contracts.Model;
using Ag1.Kernel.Context.Compiler;
using Ag1.Tools.Catalog;

namespace Ag1.Scenarios.Tests.Support;

/// <summary>
/// The context window of a scenario (plan revision 53, V3). P4.7 sets 8,000 tokens, written when a request's fixed head
/// held the P3 tools; with twenty tools the head alone is above that window's working target. The scenarios keep the
/// room for history that 8,000 tokens gave: the target of 8,000 tokens less the head of the P3 tools, both measured
/// now. The window is today's head plus that room, as a working target of 62 %. The room at the low-water mark is kept
/// as well (plan revision 54, V3a): the share of the target a rebase reduces to is set so that the low-water mark is
/// today's head plus the room that 8,000 tokens gave there, within the range the compiler takes. Today's head is that of the
/// tools a scenario's session is offered (plan revision 114, C13): it has no MCP server and no GitHub token, so its requests carry
/// neither the MCP tools nor <c>github</c>, and neither is counted. A profile whose head is more than half its target is refused
/// before anything is sent (audit 2026-12-02, V4), so the room is never less than the head: the room 8,000 tokens gave, or the
/// head, whichever is larger.
/// </summary>
internal static class ScenarioWindow
{
    private const int PlanWindow = 8_000;
    private const decimal TargetRatio = 0.62m;
    private const decimal LowWaterRatio = 0.78m;
    private const decimal MinLowWaterRatio = 0.55m;
    private static readonly string[] P3Tools = ["read", "ls", "grep", "find", "write", "edit", "shell"];

    /// <summary>The room for history an 8,000-token window gave with the P3 tools.</summary>
    public static int HistoryRoom => (int)(PlanWindow * TargetRatio) - HeadTokens(P3Tools);

    /// <summary>The room for history at the low-water mark that an 8,000-token window gave with the P3 tools.</summary>
    public static int LowWaterRoom => (int)((int)(PlanWindow * TargetRatio) * LowWaterRatio) - HeadTokens(P3Tools);

    /// <summary>The room for history a scenario has: that of 8,000 tokens, and never less than today's head (V4).</summary>
    public static int Room => Math.Max(HistoryRoom, HeadTokens(null) + 1);

    /// <summary>The window: today's head and that room, at a working target of 62 %.</summary>
    public static int Tokens => (int)Math.Ceiling((HeadTokens(null) + Room) / TargetRatio);

    /// <summary>
    /// The share of the target that puts the low-water mark at today's head and the room that 8,000 tokens gave there, or the
    /// smallest share the compiler takes when that is less.
    /// </summary>
    public static decimal LowWater => Math.Max(MinLowWaterRatio, Math.Ceiling((HeadTokens(null) + LowWaterRoom) * 10_000m / (int)(Tokens * TargetRatio)) / 10_000m);

    /// <summary>The compiler's options for a scenario.</summary>
    public static CompilerOptions Options => new(WindowTokens: Tokens, LowWaterRatio: LowWater);

    /// <summary>
    /// The estimated tokens of a request's fixed head, with <paramref name="tools"/> or, when null, every tool a scenario's session is
    /// offered: a third of its UTF-16 units, as the budget estimates.
    /// </summary>
    public static int HeadTokens(IReadOnlyCollection<string>? tools)
    {
        string[] withheld = [.. Kernel.Sessions.OfferedCatalog.McpTools, .. Kernel.Sessions.OfferedCatalog.GitHubTools, .. Kernel.Sessions.OfferedCatalog.PreviewTools];
        byte[] encoded = ModelCodec.EncodeTools([.. ToolCatalog.CreateDefault().Entries.Where(entry => tools is null ? !withheld.Contains(entry.Name, StringComparer.Ordinal) : tools.Contains(entry.Name, StringComparer.Ordinal)).Select(static entry => entry.ToDefinition())]);
        int units = Kernel.Context.SystemPrompt.Text.Length + Encoding.UTF8.GetCharCount(encoded);
        return (units + 2) / 3;
    }
}
