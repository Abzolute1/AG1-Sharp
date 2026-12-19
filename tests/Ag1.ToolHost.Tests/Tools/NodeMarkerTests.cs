using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Tools;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>Commands report pipe failures independently of captured output. Only complete records in a bounded sample count.</summary>
public sealed class NodeMarkerTests
{
    [Theory]
    [InlineData("refused\n", "Refused")]
    [InlineData("refused\r\nlost\r\nrefused\n", "Lost")]
    [InlineData("\r\n", "None")]
    [InlineData("not a refusal\n", "None")]
    [InlineData("lost in another program", "None")]
    public void Commands_have_distinct_files_which_are_consumed_once(string body, string expected)
    {
        using var workspace = new TestWorkspace();
        var config = ToolHostConfig.For(workspace.Grant, ContainmentTier.ReadOnly, contained: true, []);
        var first = Assert.IsType<NodeRefusals>(NodeRefusals.For(config));
        var other = Assert.IsType<NodeRefusals>(NodeRefusals.For(config));
        Assert.NotEqual(first.Path, other.Path, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(first.Path, first.Variables[NodeSandbox.RefusalsVariable]);
        Assert.Null(NodeRefusals.For(config with { Tier = ContainmentTier.HostControl }));
        Assert.Null(NodeRefusals.For(config with { Contained = false }));
        File.WriteAllText(first.Path, body);
        Assert.Equal(NodeRefusal.None, other.Take());
        Assert.Equal(expected, first.Take().ToString());
        Assert.False(File.Exists(first.Path));
        Assert.Equal(NodeRefusal.None, first.Take());
    }

    [Fact]
    public void A_long_marker_cannot_turn_a_partial_word_into_a_lost_exit_code()
    {
        using var workspace = new TestWorkspace();
        var config = ToolHostConfig.For(workspace.Grant, ContainmentTier.ReadOnly, contained: true, []);
        var marker = Assert.IsType<NodeRefusals>(NodeRefusals.For(config));
        const string Start = "refused\n";
        string padding = new(' ', NodeRefusals.MaxMarkerChars - Start.Length - "lost".Length);
        File.WriteAllText(marker.Path, Start + padding + "lost" + new string('x', 1024 * 1024));
        Assert.Equal(NodeRefusal.Refused, marker.Take());
        Assert.False(File.Exists(marker.Path));
    }

    [Fact]
    public void The_embedded_preload_is_published_whole_with_quoted_options_even_when_setup_is_repeated()
    {
        using var workspace = new TestWorkspace();
        string folder = Directory.CreateDirectory(Path.Combine(workspace.Root, "some space")).FullName;
        const string Previous = "--trace-warnings";
        string options = Assert.IsType<string>(NodeSandbox.Install(folder, Previous + "  "));
        string path = Assert.Single(Directory.GetFiles(folder));
        Assert.Equal(Previous + " --require \"" + path.Replace('\\', '/') + "\"", options);
        string code = File.ReadAllText(path);
        Assert.Contains(NodeSandbox.RefusalsVariable, code, StringComparison.Ordinal);
        Assert.Contains(NodeSandbox.Marker, code, StringComparison.Ordinal);
        Assert.Equal(options, NodeSandbox.Install(folder, Previous));
        Assert.Equal(code, File.ReadAllText(path));
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(Previous, NodeSandbox.Install(folder, Previous));
            Assert.Equal(code, File.ReadAllText(path));
        }

        Assert.Single(Directory.GetFiles(folder));
        Assert.Equal(Previous, NodeSandbox.Install(Path.Combine(folder, "missing"), Previous));
        Assert.Equal("--require \"" + path.Replace('\\', '/') + "\"", NodeSandbox.Install(folder, null));
    }
}
