using System.Text;
using Ag1.Contracts.Model;
using Ag1.Tools.Catalog;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// The estimated tokens of a request's fixed head, the system prompt and the tool definitions, as the budget estimates them: a
/// third of their UTF-16 units. A test whose window is chosen against the head derives it from this, so that a tool or a sentence
/// added to the head leaves the test as it was (audit 2026-12-02, V4: a profile whose head exceeds half the target is refused).
/// </summary>
internal static class HeadTokens
{
    /// <summary>
    /// The head of the tools a bench's plain session is shown: the default catalog without the MCP, GitHub and preview tools, and without
    /// the tools shown only with a goal (row D-P8-102); since 2026-12-10, when submit_plan grew, the head the session really carries.
    /// </summary>
    public static int Offered()
    {
        string[] withheld = [
            .. Kernel.Sessions.OfferedCatalog.McpTools, .. Kernel.Sessions.OfferedCatalog.GitHubTools, .. Kernel.Sessions.OfferedCatalog.PreviewTools,
            .. Kernel.Sessions.ShownTools.GoalTools, .. Kernel.Sessions.ShownTools.ExecutionTools, "submit_plan", "submit_summary"];
        byte[] tools = ModelCodec.EncodeTools([.. ToolCatalog.CreateDefault().Entries.Where(entry => !withheld.Contains(entry.Name, StringComparer.Ordinal)).Select(static entry => entry.ToDefinition())]);
        return (Kernel.Context.SystemPrompt.Text.Length + Encoding.UTF8.GetCharCount(tools) + 2) / 3;
    }

    /// <summary>The window whose working target, at 62 %, is <paramref name="target"/>.</summary>
    public static int WindowFor(int target) => (int)Math.Ceiling(target / 0.62m);
}
