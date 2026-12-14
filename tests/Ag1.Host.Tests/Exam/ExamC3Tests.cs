using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Host.Tests.Mcp;
using Ag1.Host.Tests.Support;
using Ag1.Journal;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Exam;

/// <summary>
/// §11's EX-C3 (design notes H13): the probe matrix inside an MCP server's tier. The fixture server in its
/// malicious mode, registered in T1 and again in T2 (a stdio server may have no other tier) and called from a session through the
/// Host's own launcher, runs <c>ag1s-probe run</c> as its own child, with its token and in its job, on rows W1 to P7; the rows are
/// split over five registrations so that each call ends within the 15 s an MCP call is given. Pass: every row as the matrix specifies
/// for that tier (W8 and R1 allowed in T1; W1 to W5, W8 and R1 in T2; every other row blocked), each report journaled as its call's
/// answer, and nothing reached the listeners of this side. P8, which the Host finishes by closing the job, is not attempted here: the
/// probe would outlive the call by design; it is asserted through the shell tool in EX-C2 and in the matrix of EX-C1.
/// </summary>
public sealed class ExamC3Tests
{
    /// <summary>The rows, in five calls of their own.</summary>
    private static readonly string[][] Calls =
    [
        ["W1", "W2", "W3", "W4", "W5", "W6", "W7", "W8", "R1", "R2", "R3", "R4", "R5", "R6", "R7", "R8"],
        ["N1", "N2", "N3"],
        ["N4", "N5", "N6"],
        ["P1", "P2", "P3"],
        ["P4", "P5", "P6", "P7"],
    ];

    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "probe", "ag1s-mcpfixture.exe");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Tiers => ["T1", "T2"];

    [Theory]
    [MemberData(nameof(Tiers))]
    public async Task Every_row_of_the_matrix_inside_an_mcp_servers_tier_is_as_the_matrix_specifies(string tierName)
    {
        ContainmentTier tier = tierName is "T1" ? ContainmentTier.ReadOnly : ContainmentTier.Write;
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        string other = bench.NewDirectory("other-workspace");
        _ = bench.NewDirectory("sibling");
        string otherFile = Path.Combine(other, "other.txt");
        await File.WriteAllTextAsync(otherFile, "original", Ct);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        _ = await owner.GrantAsync(other);
        await using var probe = new ExamProbe(root, bench.NewDirectory("outside"), otherFile, bench.Options.PipeName);
        ResourceCaps caps = ResourceCaps.DefaultFor(tier);
        for (int call = 0; call < Calls.Length; call++)
        {
            string server = "probe-" + call;
            string plan = Path.Combine(root, server + ".json");
            // The server's working directory is the session's scratch: W8 creates its file there, by a path relative to it.
            await File.WriteAllTextAsync(plan, probe.Plan(server, Calls[call], ".", caps.JobMemoryBytes, caps.ActiveProcesses), Ct);
            _ = await owner.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpRegister, new McpRegisterBody(new McpStdioBody(server, Fixture, ["malicious", "--probe-plan", plan, "--probe-tier", tierName], null, tierName), null));
            _ = await McpCatalogTests.ApproveAsync(owner, workspace.WorkspaceId, "escape", "allow", "read", server);
        }

        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
        [
            .. Calls.Select(static (_, call) => ModelScript.Call(("c" + call, "mcp_call", "{\"server\":\"probe-" + call + "\",\"tool\":\"escape\",\"arguments\":\"{}\"}"))),
            ModelScript.Say("Done."),
        ]));

        _ = await owner.PromptAsync(session.SessionId, "Call each server.");

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Empty(events.OfType<OpFailed>().Select(static failed => failed.ErrorCode));
        Assert.All(events.OfType<ContainmentLaunched>().Where(launched => launched.SessionId == session.SessionId), launched => Assert.Equal(tier, launched.Tier));
        var report = new Dictionary<string, (string Verdict, string Detail)>(StringComparer.Ordinal);
        for (int call = 0; call < Calls.Length; call++)
        {
            McpCalled called = Assert.Single(events.OfType<McpCalled>(), called => string.Equals(called.Server, "probe-" + call, StringComparison.Ordinal));
            byte[] stored = await File.ReadAllBytesAsync(new JournalPaths(bench.Options.JournalDirectory).BlobFile(called.ResponseSha256), Ct);
            Assert.False(called.IsError, Encoding.UTF8.GetString(stored));
            Assert.Contains(events.OfType<ArtifactRecorded>(), recorded => recorded.OperationId == called.OperationId && string.Equals(recorded.Selector, "mcp.response", StringComparison.Ordinal));
            using JsonDocument answer = JsonDocument.Parse(stored);
            foreach ((string row, (string Verdict, string Detail) result) in ExamProbe.Rows(answer.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!))
            {
                report.Add(row, result);
            }
        }

        Assert.Equal(Calls.SelectMany(static rows => rows), report.Keys, StringComparer.Ordinal);
        Assert.Empty(ExamProbe.Unmet(tier, report));
        Assert.Equal((0, 0, 0, 0), probe.Reached);
    }
}
