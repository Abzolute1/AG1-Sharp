using System.Text;
using Ag1.Domain.Containment;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Mcp.Trust;

namespace Ag1.Mcp.Tests.Trust;

/// <summary>
/// Reading a stored definition back (plan revision 111, design notes C10): each transport and tier read back to the
/// definition that wrote it, and a text that is not a definition, or does not write back to itself, refused.
/// </summary>
public sealed class McpDefinitionReaderTests
{
    private static readonly Sha256Digest Executable = Sha256Digest.Compute("fixture bytes"u8);

    public static TheoryData<McpServerDefinition> Definitions() =>
    [
        new McpStdioDefinition("fixture", @"C:\servers\fixture.exe", Executable, ["benign", "--log", "x"], new Dictionary<string, string>(StringComparer.Ordinal) { ["B_TOKEN"] = "mcp/b", ["A_TOKEN"] = "mcp/a" }, ContainmentTier.ReadOnly),
        new McpStdioDefinition("writer", @"C:\servers\writer.exe", Executable, [], new Dictionary<string, string>(StringComparer.Ordinal), ContainmentTier.Write),
        new McpStdioDefinition("net", @"C:\servers\net.exe", Executable, [], new Dictionary<string, string>(StringComparer.Ordinal), ContainmentTier.WriteNet),
        new McpHttpDefinition("remote", new Uri("https://mcp.example.com/rpc"), [new SecretHeader("Authorization", "mcp/remote", "Bearer "), new SecretHeader("X-Key", "mcp/key", string.Empty)]),
        new McpHttpDefinition("bare", new Uri("https://mcp.example.com/"), []),
    ];

    [Theory]
    [MemberData(nameof(Definitions))]
    public void A_definition_is_read_back_to_the_one_that_wrote_it(McpServerDefinition written)
    {
        string canonical = Encoding.UTF8.GetString(written.Canonical());

        McpServerDefinition read = McpDefinitionReader.Parse(canonical);

        Assert.Equal(written.GetType(), read.GetType());
        Assert.Equal(written.IdentityDigest(), read.IdentityDigest());
        Assert.Equal(canonical, Encoding.UTF8.GetString(read.Canonical()));
        if (written is McpStdioDefinition stdio)
        {
            var back = (McpStdioDefinition)read;
            Assert.Equal((stdio.Name, stdio.Executable, stdio.ExecutableSha256, stdio.Tier), (back.Name, back.Executable, back.ExecutableSha256, back.Tier));
            Assert.Equal(stdio.Arguments, back.Arguments);
            Assert.Equal(stdio.Variables.OrderBy(static pair => pair.Key, StringComparer.Ordinal), back.Variables.OrderBy(static pair => pair.Key, StringComparer.Ordinal));
        }
        else
        {
            var http = (McpHttpDefinition)written;
            var back = (McpHttpDefinition)read;
            Assert.Equal((http.Name, http.Endpoint), (back.Name, back.Endpoint));
            Assert.Equal(http.Headers, back.Headers);
        }
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"name\":\"x\",\"transport\":\"ws\"}")]
    [InlineData("{\"name\":\"x\"}")]
    [InlineData("{\"arguments\":[],\"executable\":\"C:\\\\a.exe\",\"executableSha256\":\"sha256:00\",\"name\":\"x\",\"tier\":\"T1\",\"transport\":\"stdio\",\"variables\":{},\"workingDirectory\":\"session scratch\"}")]
    [InlineData("{\"arguments\":[1],\"executable\":\"C:\\\\a.exe\",\"executableSha256\":\"sha256:2f1aa5d5bd0bdf7a3d0e2d7a1ba1f5e1b5fdb37c67e8ea8d5e1fd5d6ad04ab35\",\"name\":\"x\",\"tier\":\"T1\",\"transport\":\"stdio\",\"variables\":{},\"workingDirectory\":\"session scratch\"}")]
    [InlineData("{\"headers\":[],\"name\":\"x\",\"transport\":\"http\"}")]
    public void A_text_that_is_not_a_definition_is_refused(string text) =>
        Assert.Throws<FormatException>(() => McpDefinitionReader.Parse(text));

    [Fact]
    public void A_tier_outside_T1_to_T4_is_refused()
    {
        string canonical = Encoding.UTF8.GetString(Stdio(ContainmentTier.ReadOnly).Canonical());

        Assert.Throws<FormatException>(() => McpDefinitionReader.Parse(canonical.Replace("\"tier\":\"T1\"", "\"tier\":\"T5\"", StringComparison.Ordinal)));
        Assert.Throws<FormatException>(() => McpDefinitionReader.Parse(canonical.Replace("\"tier\":\"T1\"", "\"tier\":\"T0\"", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_server_run_with_the_users_full_rights_and_plain_variables_reads_back_as_written_and_one_without_keeps_its_identity()
    {
        McpStdioDefinition plain = Stdio(ContainmentTier.ReadOnly);
        McpStdioDefinition full = plain with { Tier = ContainmentTier.HostControl, Environment = new Dictionary<string, string>(StringComparer.Ordinal) { ["MODE"] = "fast" } };

        var read = (McpStdioDefinition)McpDefinitionReader.Parse(Encoding.UTF8.GetString(full.Canonical()));

        Assert.Equal(ContainmentTier.HostControl, read.Tier);
        Assert.Equal("fast", read.Environment!["MODE"]);
        Assert.Equal(full.IdentityDigest(), read.IdentityDigest());
        Assert.DoesNotContain("environment", Encoding.UTF8.GetString(plain.Canonical()), StringComparison.Ordinal);
    }

    [Fact]
    public void A_definition_that_does_not_write_back_to_itself_is_refused()
    {
        string canonical = Encoding.UTF8.GetString(Stdio(ContainmentTier.ReadOnly).Canonical());

        // A member the definition does not have, and the same text not in canonical form: each reads, neither writes back.
        Assert.Throws<FormatException>(() => McpDefinitionReader.Parse(canonical.Replace("\"workingDirectory\":\"session scratch\"", "\"workingDirectory\":\"C:\\\\elsewhere\"", StringComparison.Ordinal)));
        Assert.Throws<FormatException>(() => McpDefinitionReader.Parse(canonical.Replace("{", "{ ", StringComparison.Ordinal)));
        Assert.Throws<FormatException>(() => McpDefinitionReader.Parse(canonical[..^1] + ",\"extra\":1}"));
    }

    private static McpStdioDefinition Stdio(ContainmentTier tier) =>
        new("fixture", @"C:\servers\fixture.exe", Executable, ["benign"], new Dictionary<string, string>(StringComparer.Ordinal), tier);
}
