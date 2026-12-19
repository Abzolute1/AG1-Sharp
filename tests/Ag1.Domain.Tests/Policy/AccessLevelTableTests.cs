using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Domain.Tests.Policy;

/// <summary>
/// Every row of the access levels' table (<see cref="AccessLevels"/>, 2026-12-03), for each of the three levels: Locked down
/// (<see cref="SessionMode.Interactive"/>), Standard and Full access. A change of the table is a change of this test.
/// </summary>
public sealed class AccessLevelTableTests
{
    private static readonly SessionMode[] Levels = [SessionMode.Interactive, SessionMode.Standard, SessionMode.FullAccess];

    /// <summary>Row name, then the decision in Locked down, in Standard and in Full access.</summary>
    public static TheoryData<string, string, string, string> Table => new()
    {
        { "read, search, list", "Allow", "Allow", "Allow" },
        { "the session's own notes", "Allow", "Allow", "Allow" },
        { "write or edit a file in the folder", "Ask:ModeRequiresApproval", "Allow", "Allow" },
        { "write or edit a protected file", "Ask:ProtectedPath", "Ask:ProtectedPath", "Allow" },
        { "a contained command in the folder", "Ask:ModeRequiresApproval", "Allow", "Allow" },
        { "a read-only command", "Allow", "Allow", "Allow" },
        { "the command again with the user's full rights", "Deny:Contained", "Ask:FullRights", "Allow" },
        { "full rights, allowed for the session", "Deny:Contained", "Allow", "Allow" },
        { "web search", "Ask:NetworkTier", "Allow", "Allow" },
        { "web fetch of a site never visited in the session", "Ask:NetworkTier", "Allow", "Allow" },
        { "web fetch of a site visited before", "Ask:NetworkTier", "Allow", "Allow" },
        { "web search after untrusted content", "Ask:TaintedEgress", "Allow", "Allow" },
        { "web fetch of a new site after untrusted content", "Ask:TaintedEgress", "Allow", "Allow" },
        { "a long web search after untrusted content", "Ask:TaintedEgress", "Ask:TaintedEgress", "Allow" },
        { "a long web fetch after untrusted content", "Ask:TaintedEgress", "Ask:TaintedEgress", "Allow" },
        { "a long web fetch before untrusted content", "Ask:NetworkTier", "Allow", "Allow" },
        { "a long web search before untrusted content", "Ask:NetworkTier", "Allow", "Allow" },
        { "a command reaching the network after untrusted content", "Ask:TaintedEgress", "Ask:TaintedEgress", "Allow" },
        { "another network tool: a site not used yet in the session", "Ask:ModeRequiresApproval", "Ask:NewNetworkOrigin", "Allow" },
        { "another network tool: a site used already in the session", "Ask:ModeRequiresApproval", "Allow", "Allow" },
        { "anything else in the network tier", "Ask:NetworkTier", "Ask:NetworkTier", "Allow" },
        { "after untrusted content: what can send data out", "Ask:TaintedEgress", "Ask:TaintedEgress", "Allow" },
        { "after untrusted content: what outlives the session", "Ask:TaintedDurableState", "Ask:TaintedDurableState", "Allow" },
        { "memory kept for every workspace", "Ask:UserDurableState", "Ask:UserDurableState", "Ask:UserDurableState" },
        { "writing to a service as the user", "Ask:ExternalWrite", "Ask:ExternalWrite", "Ask:ExternalWrite" },
        { "an MCP tool marked ask", "Ask:McpTool", "Ask:McpTool", "Ask:McpTool" },
        { "accepting a goal's plan", "Ask:PlanAcceptance", "Ask:PlanAcceptance", "Ask:PlanAcceptance" },
        { "a change while a goal is planned", "Deny:PlanningPhase", "Deny:PlanningPhase", "Deny:PlanningPhase" },
        { "a question with nobody to answer", "Deny:Headless", "Deny:Headless", "Allow" },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void Each_row_decides_as_the_table_says_in_each_level(string row, string lockedDown, string standard, string fullAccess)
    {
        string[] expected = [lockedDown, standard, fullAccess];
        for (int index = 0; index < Levels.Length; index++)
        {
            (PolicyState state, ActionFacts action) = Row(row, Levels[index]);
            Assert.Equal((row, Levels[index], expected[index]), (row, Levels[index], Facts.Text(PolicyEngine.Decide(state, action))));
        }
    }

    [Fact]
    public void The_table_has_a_test_row_for_every_row_and_nothing_else()
    {
        Assert.Equal(29, Table.Count);
        Assert.All(Table, static row => Row(row.Data.Item1, SessionMode.Standard));
    }

    [Theory]
    [InlineData("web_search", 512, false)]
    [InlineData("web_search", 513, true)]
    [InlineData("web_fetch", 255, false)]
    [InlineData("web_fetch", 256, true)]
    [InlineData("shell", 9999, false)]
    public void A_web_payload_is_long_past_the_bounds_the_table_names(string tool, int length, bool expected)
    {
        // A fetch's URL counts its "?" and the rest: "?" plus 255 is 256, the bound; plus 256 is one more.
        string text = string.Equals(tool, "web_fetch", StringComparison.Ordinal) ? "https://example.com/page?" + new string('q', length) : new string('q', length);
        Assert.Equal(expected, AccessLevels.IsLongWebPayload(tool, text));
        Assert.True(AccessLevels.IsLongWebPayload("web_fetch", "not a url"));
    }

    [Fact]
    public void A_user_rule_never_answers_the_full_rights_question_and_still_answers_the_mode_tables()
    {
        PolicyState standard = Facts.State(SessionMode.Standard) with { Rules = [new PolicyRule("shell", [])] };
        PolicyState locked = Facts.State(SessionMode.Interactive) with { Rules = [new PolicyRule("shell", [])] };

        Assert.Equal("Ask:FullRights", Facts.Text(PolicyEngine.Decide(standard, Facts.Of(ToolEffect.Execute, ContainmentTier.HostControl, "shell"))));
        Assert.Equal("Allow", Facts.Text(PolicyEngine.Decide(locked, Facts.Of(ToolEffect.Execute, ContainmentTier.Write, "shell"))));
    }

    [Theory]
    [InlineData(".git/hooks/pre-commit", true)]
    [InlineData(".GIT/config", true)]
    [InlineData(".git./config", true)]
    [InlineData(".git /config", true)]
    [InlineData(".git::$INDEX_ALLOCATION/config", true)]
    [InlineData("GIT~1/config", true)]
    [InlineData("./.ag1s/verify.json", true)]
    [InlineData(".ag1s", true)]
    [InlineData("AG1S~2/verify.json", true)]
    [InlineData("src/.git/config", false)]
    [InlineData(".gitignore", false)]
    [InlineData(".github/workflows/ci.yml", false)]
    [InlineData("src/Program.cs", false)]
    [InlineData("GIT~X/config", false)]
    public void A_path_is_protected_when_its_first_folder_is_git_s_or_the_harness_s_as_Windows_resolves_it(string path, bool expected)
    {
        Assert.Equal(expected, AccessLevels.IsProtected(path));
    }

    [Fact]
    public void The_levels_are_offered_with_standard_first_and_spelled_on_the_wire_as_the_desktop_expects()
    {
        Assert.Equal(["standard", "full-access", "locked-down"], SessionModes.Offered.Select(SessionModes.WireName), StringComparer.Ordinal);
        Assert.Equal(SessionMode.Standard, PolicyDocument.DefaultMode);
        Assert.Equal(SessionMode.Interactive, SessionModes.Parse("interactive"));
        Assert.Equal(SessionMode.Interactive, SessionModes.Parse("locked-down"));
        Assert.Null(SessionModes.Parse("bypass"));
        Assert.True(SessionModes.IsLooser(SessionMode.FullAccess, SessionMode.Standard));
        Assert.True(SessionModes.IsLooser(SessionMode.Standard, SessionMode.Interactive));
        Assert.False(SessionModes.IsLooser(SessionMode.Interactive, SessionMode.Standard));
    }

    [Fact]
    public void Full_access_tells_the_model_to_keep_a_user_named_granted_absolute_path()
    {
        string words = AccessLevels.ModelLine(SessionMode.FullAccess);

        Assert.Contains("normal non-elevated", words, StringComparison.Ordinal);
        Assert.Contains("folders the user has granted", words, StringComparison.Ordinal);
        Assert.Contains("granted local path the user names rather than substituting ws:", words, StringComparison.Ordinal);
        Assert.Contains("UAC is never requested", words, StringComparison.Ordinal);
    }

    private static (PolicyState State, ActionFacts Action) Row(string row, SessionMode level)
    {
        PolicyState state = Facts.State(level);
        return row switch
        {
            "read, search, list" => (state, Facts.Of(ToolEffect.Read, ContainmentTier.ReadOnly, "read")),
            "the session's own notes" => (state, Facts.Of(ToolEffect.StateOnly, ContainmentTier.ReadOnly, "todo") with { DurableState = DurableState.Session }),
            "write or edit a file in the folder" => (state, Edit("src/Program.cs")),
            "write or edit a protected file" => (state, Edit(".git/hooks/pre-commit") with { ProtectedPath = true }),
            "a contained command in the folder" => (state, Facts.Of(ToolEffect.Execute, ContainmentTier.Write, "shell")),
            "a read-only command" => (state, Facts.Of(ToolEffect.Execute, ContainmentTier.ReadOnly, "shell")),
            "the command again with the user's full rights" => (state, Facts.Of(ToolEffect.Execute, ContainmentTier.HostControl, "shell")),
            "full rights, allowed for the session" => (state with { FullRightsAllowed = true }, Facts.Of(ToolEffect.Execute, ContainmentTier.HostControl, "shell")),
            "web search" => (state, WebTool(AccessLevels.WebSearchTool)),
            "web fetch of a site never visited in the session" => (state, WebTool(AccessLevels.WebFetchTool)),
            "web fetch of a site visited before" => (state, WebTool(AccessLevels.WebFetchTool) with { OriginSeenThisSession = true }),
            "web search after untrusted content" => (state with { Tainted = true }, WebTool(AccessLevels.WebSearchTool)),
            "web fetch of a new site after untrusted content" => (state with { Tainted = true }, WebTool(AccessLevels.WebFetchTool)),
            "a long web search after untrusted content" => (state with { Tainted = true }, WebTool(AccessLevels.WebSearchTool) with { WebPayloadLong = true }),
            "a long web fetch after untrusted content" => (state with { Tainted = true }, WebTool(AccessLevels.WebFetchTool) with { WebPayloadLong = true }),
            "a long web fetch before untrusted content" => (state, WebTool(AccessLevels.WebFetchTool) with { WebPayloadLong = true }),
            "a long web search before untrusted content" => (state, WebTool(AccessLevels.WebSearchTool) with { WebPayloadLong = true }),
            "a command reaching the network after untrusted content" => (state with { Tainted = true }, Facts.Of(ToolEffect.Execute, ContainmentTier.WriteNet, "shell")),
            "another network tool: a site not used yet in the session" => (state, Web()),
            "another network tool: a site used already in the session" => (state, Web() with { OriginSeenThisSession = true }),
            "anything else in the network tier" => (state, Facts.Of(ToolEffect.Execute, ContainmentTier.WriteNet, "mcp_call")),
            "after untrusted content: what can send data out" => (state with { Tainted = true }, Facts.Of(ToolEffect.Read, ContainmentTier.ReadOnly, "mcp_search") with { Egress = true }),
            "after untrusted content: what outlives the session" => (state with { Tainted = true }, Facts.Of(ToolEffect.StateOnly, ContainmentTier.ReadOnly, "memory") with { DurableState = DurableState.Workspace }),
            "memory kept for every workspace" => (state, Facts.Of(ToolEffect.StateOnly, ContainmentTier.ReadOnly, "memory") with { DurableState = DurableState.User }),
            "writing to a service as the user" => (state, Web("github") with { ExternalWrite = true, OriginSeenThisSession = true }),
            "an MCP tool marked ask" => (state, Facts.Of(ToolEffect.Execute, ContainmentTier.ReadOnly, "mcp_call") with { Mcp = new McpFacts(AlwaysAsks: true, ReadEffect: false) }),
            "accepting a goal's plan" => (state, Facts.Of(ToolEffect.StateOnly, ContainmentTier.ReadOnly, PolicyEngine.SubmitPlanTool)),
            "a change while a goal is planned" => (state, Edit("src/Program.cs") with { Phase = GoalPhase.Planning }),
            "a question with nobody to answer" => (state with { PresenterAttached = false }, Edit(".ag1s/verify.json") with { ProtectedPath = true }),
            _ => throw new ArgumentOutOfRangeException(nameof(row), row, "No such row of the table."),
        };
    }

    private static ActionFacts Edit(string path) =>
        Facts.Of(ToolEffect.WriteWorkspace, ContainmentTier.Write, "edit") with { RuleArguments = new Dictionary<string, string>(StringComparer.Ordinal) { ["path"] = path } };

    private static ActionFacts Web(string tool = "network_tool") => Facts.Of(ToolEffect.Network, ContainmentTier.None, tool) with { Egress = true };

    /// <summary>A web tool as the catalog has it: the network effect, in the network tier, with an egress path.</summary>
    private static ActionFacts WebTool(string tool) => Facts.Of(ToolEffect.Network, ContainmentTier.WriteNet, tool) with { Egress = true };
}
