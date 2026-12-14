using System.Text;
using Ag1.Domain.Containment;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Mcp.Client;
using Ag1.Mcp.Trust;

namespace Ag1.Mcp.Tests.Trust;

/// <summary>
/// A server's lifecycle in its definition (audit 2026-12-02 T3, T5): the defaults written as nothing, so that a server registered
/// before keeps its identity; other numbers written, read back and part of the identity; each bound refused; a tool's own call
/// limit within the maximum; and a stdio server registered for the network tier never started.
/// </summary>
public sealed class McpLifecycleTests
{
    private static readonly Sha256Digest Executable = Sha256Digest.Compute("fixture bytes"u8);

    [Fact]
    public void The_default_lifecycle_writes_nothing_so_a_definition_of_before_keeps_its_bytes_and_identity()
    {
        // The canonical text a definition stored before lifecycles existed.
        const string Before = "{\"arguments\":[\"benign\"],\"executable\":\"C:\\\\servers\\\\fixture.exe\",\"executableSha256\":\"sha256:"
            + "PLACEHOLDER\",\"name\":\"fixture\",\"tier\":\"T1\",\"transport\":\"stdio\",\"variables\":{},\"workingDirectory\":\"session scratch\"}";
        McpStdioDefinition stdio = Stdio(null);
        string expected = Before.Replace("sha256:PLACEHOLDER", Executable.ToString(), StringComparison.Ordinal);

        Assert.Equal(expected, Encoding.UTF8.GetString(stdio.Canonical()));
        Assert.Equal(expected, Encoding.UTF8.GetString(Stdio(McpLifecycle.Default).Canonical()));
        Assert.Null(((McpStdioDefinition)McpDefinitionReader.Parse(expected)).Lifecycle);
        Assert.Equal(McpLifecycle.Default.IdleSeconds, McpDefinitionReader.Parse(expected).Life.IdleSeconds);
    }

    [Fact]
    public void A_lifecycle_of_its_own_is_written_read_back_and_part_of_the_identity()
    {
        var own = new McpLifecycle(120, 30, 900, new Dictionary<string, int>(StringComparer.Ordinal) { ["build"] = 600 });
        McpStdioDefinition stdio = Stdio(own);
        var http = new McpHttpDefinition("remote", new Uri("https://mcp.example.com/rpc"), [new SecretHeader("Authorization", "mcp.remote", "Bearer ")], own);

        foreach (McpServerDefinition written in new McpServerDefinition[] { stdio, http })
        {
            string canonical = Encoding.UTF8.GetString(written.Canonical());
            Assert.Contains("\"lifecycle\":{\"callMaxSeconds\":900,\"callSeconds\":30,\"idleSeconds\":120,\"toolSeconds\":{\"build\":600}}", canonical, StringComparison.Ordinal);
            McpServerDefinition read = McpDefinitionReader.Parse(canonical);
            Assert.Equal((written.IdentityDigest(), 120, 30, 900), (read.IdentityDigest(), read.Life.IdleSeconds, read.Life.CallSeconds, read.Life.CallMaxSeconds));
        }

        Assert.NotEqual(Stdio(null).IdentityDigest(), stdio.IdentityDigest());
        Assert.Equal(new McpCallTiming(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(900)), own.TimingOf("build"));
        Assert.Equal(new McpCallTiming(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(900)), own.TimingOf("other"));
        Assert.Equal(TimeSpan.FromMinutes(2), own.Idle);
    }

    [Theory]
    [InlineData(29, 60, 300, 0)]
    [InlineData(86_401, 60, 300, 0)]
    [InlineData(600, 0, 300, 0)]
    [InlineData(600, 301, 300, 0)]
    [InlineData(600, 60, 3_601, 0)]
    [InlineData(600, 60, 300, 301)]
    [InlineData(600, 60, 300, -1)]
    public void A_lifecycle_out_of_its_bounds_is_refused_and_not_read_back(int idle, int call, int max, int tool)
    {
        var tools = new Dictionary<string, int>(StringComparer.Ordinal);
        if (tool != 0)
        {
            tools["t"] = tool;
        }

        var refused = new McpLifecycle(idle, call, max, tools);

        Assert.NotNull(refused.Refusal());
        _ = Assert.Throws<FormatException>(() => McpDefinitionReader.Parse(Encoding.UTF8.GetString(Stdio(refused).Canonical())));
    }

    [Fact]
    public void A_stdio_server_registered_for_the_network_tier_is_read_back_and_never_started()
    {
        McpStdioDefinition networked = new("net", @"C:\servers\net.exe", Executable, [], new Dictionary<string, string>(StringComparer.Ordinal), ContainmentTier.WriteNet);

        Assert.Equal(McpStdioDefinition.NetworkRefusal, networked.StartRefusal());
        Assert.Null(Stdio(null).StartRefusal());
        Assert.Contains("no sandbox tier has it", McpStdioDefinition.NetworkRefusal, StringComparison.Ordinal);
    }

    private static McpStdioDefinition Stdio(McpLifecycle? lifecycle) =>
        new("fixture", @"C:\servers\fixture.exe", Executable, ["benign"], new Dictionary<string, string>(StringComparer.Ordinal), ContainmentTier.ReadOnly, lifecycle);
}
