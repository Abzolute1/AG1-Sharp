using System.Text;
using Ag1.Domain.Secrets;
using Ag1.Mcp.Transport;

namespace Ag1.Mcp.Tests.Client;

/// <summary>
/// The stderr tail (P7.4 contract 2; plan revision 106, design notes C5): the last 4,096 bytes kept whatever the
/// writes, decoded with replacement, and redacted when shown.
/// </summary>
public sealed class McpStderrTailTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Less_than_the_capacity_is_kept_whole()
    {
        var tail = new McpStderrTail();
        tail.Write("first "u8);
        tail.Write("second"u8);

        Assert.Equal(("first second", 12L), (tail.Text(new Redactor()), tail.Written));
    }

    [Fact]
    public void Only_the_last_4096_bytes_are_kept_across_many_writes()
    {
        var tail = new McpStderrTail();
        for (int line = 0; line < 1000; line++)
        {
            tail.Write(Encoding.ASCII.GetBytes(line.ToString("D4", System.Globalization.CultureInfo.InvariantCulture) + "\n"));
        }

        string text = tail.Text(new Redactor());
        Assert.Equal(McpStderrTail.Capacity, text.Length);
        Assert.EndsWith("0998\n0999\n", text, StringComparison.Ordinal);
        Assert.Equal(5000L, tail.Written);
    }

    [Fact]
    public void One_write_larger_than_the_capacity_keeps_its_end()
    {
        var tail = new McpStderrTail();
        tail.Write("old"u8);
        tail.Write(Encoding.ASCII.GetBytes(new string('a', 5000) + "END"));

        string text = tail.Text(new Redactor());
        Assert.Equal(McpStderrTail.Capacity, text.Length);
        Assert.EndsWith("aEND", text, StringComparison.Ordinal);
        Assert.DoesNotContain("old", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_secret_the_redactor_was_told_and_a_key_shape_are_removed()
    {
        var redactor = new Redactor();
        using var canary = new SecretValue("AG1S-MCP-CANARY-7f3a");
        Assert.True(redactor.Tell(canary));
        var tail = new McpStderrTail();
        tail.Write("token=AG1S-MCP-CANARY-7f3a key sk-ant-abcdefghijklmnop end"u8);

        string text = tail.Text(redactor);
        Assert.DoesNotContain("CANARY", text, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-ant-", text, StringComparison.Ordinal);
        Assert.Contains(Redactor.Mark, text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_byte_that_is_not_UTF_8_becomes_a_replacement_character()
    {
        var tail = new McpStderrTail();
        tail.Write([(byte)'a', 0xFF, (byte)'b']);

        Assert.Equal("a�b", tail.Text(new Redactor()));
    }

    [Fact]
    public async Task Pumping_a_stream_reads_it_to_its_end_and_keeps_its_last_bytes()
    {
        var tail = new McpStderrTail();
        await tail.PumpAsync(new MemoryStream(Encoding.ASCII.GetBytes(new string('x', 10_000) + "last")), Ct);

        Assert.Equal(10_004L, tail.Written);
        Assert.EndsWith("xlast", tail.Text(new Redactor()), StringComparison.Ordinal);
    }
}
