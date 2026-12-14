using System.Text;
using System.Text.Json;
using Ag1.Domain.Containment;
using Ag1.Domain.Mcp;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Mcp.Trust;
using Ag1.Mcp.Wire;

namespace Ag1.Mcp.Tests.Trust;

/// <summary>
/// A server's definition and a tool's metadata digest (P7.4 contracts 3 and 4; plan revision 109, design notes C8):
/// canonical bytes written out, the identity digest their SHA-256, any change a new identity, the vault by reference only.
/// </summary>
public sealed class McpTrustTests
{
    private static readonly Sha256Digest Executable = Sha256Digest.Compute("fixture bytes"u8);

    [Fact]
    public void A_stdio_definition_is_canonical_with_its_working_directory_shown_and_its_variables_by_reference()
    {
        var definition = Stdio(new Dictionary<string, string>(StringComparer.Ordinal) { ["Z_TOKEN"] = "mcp/z", ["A_KEY"] = "mcp/a" });

        Assert.Equal(
            "{\"arguments\":[\"benign\",\"--log\",\"x y\"],\"executable\":\"C:\\\\tools\\\\ag1s-mcpfixture.exe\",\"executableSha256\":\"" + Executable
                + "\",\"name\":\"fixture\",\"tier\":\"T1\",\"transport\":\"stdio\",\"variables\":{\"A_KEY\":\"mcp/a\",\"Z_TOKEN\":\"mcp/z\"},\"workingDirectory\":\"session scratch\"}",
            Encoding.UTF8.GetString(definition.Canonical()));
        Assert.Equal(Sha256Digest.Compute(definition.Canonical()), definition.IdentityDigest());
    }

    [Fact]
    public void An_http_definition_is_canonical_with_its_headers_by_reference()
    {
        var definition = new McpHttpDefinition("remote", new Uri("https://mcp.example.com/rpc"), [new SecretHeader("Authorization", "mcp/remote", "Bearer ")]);

        Assert.Equal(
            "{\"endpoint\":\"https://mcp.example.com/rpc\",\"headers\":[{\"name\":\"Authorization\",\"prefix\":\"Bearer \",\"secret\":\"mcp/remote\"}],\"name\":\"remote\",\"transport\":\"http\"}",
            Encoding.UTF8.GetString(definition.Canonical()));
    }

    [Fact]
    public void Any_change_of_a_definition_is_a_new_identity_and_the_order_of_its_variables_is_not()
    {
        McpStdioDefinition base_ = Stdio(new Dictionary<string, string>(StringComparer.Ordinal) { ["A"] = "r1", ["B"] = "r2" });
        Sha256Digest identity = base_.IdentityDigest();

        Assert.Equal(identity, Stdio(new Dictionary<string, string>(StringComparer.Ordinal) { ["B"] = "r2", ["A"] = "r1" }).IdentityDigest());
        Assert.All(
            new McpServerDefinition[]
            {
                base_ with { Name = "fixture2" },
                base_ with { Executable = @"C:\tools\other.exe" },
                base_ with { ExecutableSha256 = Sha256Digest.Compute("other bytes"u8) },
                base_ with { Arguments = ["benign", "--log"] },
                base_ with { Variables = new Dictionary<string, string>(StringComparer.Ordinal) { ["A"] = "r1", ["B"] = "r3" } },
                base_ with { Tier = ContainmentTier.Write },
            },
            other => Assert.NotEqual(identity, other.IdentityDigest()));
    }

    [Fact]
    public void A_tools_metadata_digest_covers_its_name_description_and_schema_and_not_their_layout()
    {
        Sha256Digest digest = McpToolDigest.Of(Tool("echo", "Returns its text.", "{\"type\":\"object\",\"properties\":{\"text\":{\"type\":\"string\"}}}"));

        Assert.Equal(Sha256Digest.Compute("{\"description\":\"Returns its text.\",\"inputSchema\":{\"properties\":{\"text\":{\"type\":\"string\"}},\"type\":\"object\"},\"name\":\"echo\"}"u8), digest);
        Assert.Equal(digest, McpToolDigest.Of(Tool("echo", "Returns its text.", "{ \"properties\": {\"text\": {\"type\":\"string\"}}, \"type\": \"object\" }")));
        Assert.NotEqual(digest, McpToolDigest.Of(Tool("echo", "Returns its text!", "{\"type\":\"object\",\"properties\":{\"text\":{\"type\":\"string\"}}}")));
        Assert.NotEqual(digest, McpToolDigest.Of(Tool("echo2", "Returns its text.", "{\"type\":\"object\",\"properties\":{\"text\":{\"type\":\"string\"}}}")));
        Assert.NotEqual(digest, McpToolDigest.Of(Tool("echo", "Returns its text.", "{\"type\":\"object\"}")));
    }

    [Fact]
    public void A_tool_without_a_description_is_digested_without_one_and_not_as_an_empty_one()
    {
        Sha256Digest none = McpToolDigest.Of(Tool("echo", null, "{}"));

        Assert.Equal(Sha256Digest.Compute("{\"inputSchema\":{},\"name\":\"echo\"}"u8), none);
        Assert.NotEqual(none, McpToolDigest.Of(Tool("echo", string.Empty, "{}")));
    }

    [Theory]
    [InlineData("fixture", true)]
    [InlineData("a", true)]
    [InlineData("my-server_2", true)]
    [InlineData("a-name-that-is-thirty-two-chars0", true)]
    [InlineData("a-name-that-is-thirty-three-chars", false)]
    [InlineData("Fixture", false)]
    [InlineData("1st", false)]
    [InlineData("-x", false)]
    [InlineData("", false)]
    [InlineData("fix.ture", false)]
    [InlineData("fixture\n", false)]
    public void A_servers_name_is_a_lower_case_letter_then_up_to_31_more(string name, bool valid) =>
        Assert.Equal(valid, McpNames.IsServerName(name));

    [Fact]
    public void The_trust_words_are_the_three_permissions_and_the_four_effects()
    {
        Assert.All(["ask", "allow", "deny"], static word => Assert.True(McpTrustWords.IsPermission(word)));
        Assert.All(["read", "write", "unknown", "consequential"], static word => Assert.True(McpTrustWords.IsEffect(word)));
        Assert.All(["Ask", "always", "", null], static word => Assert.False(McpTrustWords.IsPermission(word)));
        Assert.All(["Read", "delete", "", null], static word => Assert.False(McpTrustWords.IsEffect(word)));
        Assert.True(McpNames.IsToolName(new string('t', 128)));
        Assert.False(McpNames.IsToolName(new string('t', 129)));
        Assert.False(McpNames.IsToolName(string.Empty));
    }

    private static McpStdioDefinition Stdio(IReadOnlyDictionary<string, string> variables) =>
        new("fixture", @"C:\tools\ag1s-mcpfixture.exe", Executable, ["benign", "--log", "x y"], variables, ContainmentTier.ReadOnly);

    private static McpToolDefinition Tool(string name, string? description, string schema)
    {
        using JsonDocument document = JsonDocument.Parse(schema);
        return new McpToolDefinition(name, description, document.RootElement.Clone());
    }
}
